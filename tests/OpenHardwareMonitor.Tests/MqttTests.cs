/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Integrations;
using OpenHardwareMonitor.Hardware.Integrations.Mqtt;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class MqttPacketTests {

    [Theory]
    [InlineData(0, new byte[] { 0x00 })]
    [InlineData(127, new byte[] { 0x7F })]
    [InlineData(128, new byte[] { 0x80, 0x01 })]
    [InlineData(16383, new byte[] { 0xFF, 0x7F })]
    [InlineData(16384, new byte[] { 0x80, 0x80, 0x01 })]
    [InlineData(2097151, new byte[] { 0xFF, 0xFF, 0x7F })]
    [InlineData(2097152, new byte[] { 0x80, 0x80, 0x80, 0x01 })]
    [InlineData(268435455, new byte[] { 0xFF, 0xFF, 0xFF, 0x7F })]
    public void EncodesRemainingLengthAsInTheSpecification(int length, byte[] expected) {
      Assert.Equal(expected, MqttPackets.EncodeRemainingLength(length));
    }

    [Fact]
    public void RejectsLengthsOutOfRange() {
      Assert.Throws<ArgumentOutOfRangeException>(() => MqttPackets.EncodeRemainingLength(268435456));
      Assert.Throws<ArgumentOutOfRangeException>(() => MqttPackets.EncodeRemainingLength(-1));
    }

    [Fact]
    public void EncodesAMinimalConnect() {
      byte[] packet = MqttPackets.Connect("ohm", null, null, 60, true, null);
      Assert.Equal(new byte[] {
        0x10, 15,                         // CONNECT, remaining length
        0, 4, (byte)'M', (byte)'Q', (byte)'T', (byte)'T',
        4,                                // protocol level 3.1.1
        0x02,                             // clean session
        0, 60,                            // keep alive
        0, 3, (byte)'o', (byte)'h', (byte)'m'
      }, packet);
    }

    [Fact]
    public void EncodesConnectWithCredentialsAndWill() {
      MqttWill will = new MqttWill("ohm/pc/availability", Encoding.UTF8.GetBytes("offline"),
        MqttQos.AtLeastOnce, true);
      byte[] packet = MqttPackets.Connect("ohm-pc", "user", Encoding.UTF8.GetBytes("pässword"),
        30, true, will);
      MqttPacket parsed = MqttPackets.Read(new MemoryStream(packet));
      Assert.Equal(MqttPacketType.Connect, parsed.Type);
      // Flags: user name, password, will retain, will QoS 1, will, clean session.
      Assert.Equal(0x80 | 0x40 | 0x20 | 0x08 | 0x04 | 0x02, parsed.Body[7]);
      FakeMqttBroker.ConnectInfo info = FakeMqttBroker.ParseConnect(parsed.Body);
      Assert.Equal("ohm-pc", info.ClientId);
      Assert.Equal("user", info.Username);
      Assert.Equal("pässword", info.Password);
      Assert.Equal((ushort)30, info.KeepAlive);
      Assert.Equal("ohm/pc/availability", info.WillTopic);
      Assert.Equal("offline", info.WillPayload);
      Assert.True(info.WillRetain);
      Assert.Equal(MqttQos.AtLeastOnce, info.WillQos);
    }

    [Fact]
    public void APasswordNeedsAUserName() {
      Assert.Throws<ArgumentException>(() =>
        MqttPackets.Connect("x", null, new byte[] { 1 }, 60, true, null));
    }

    [Fact]
    public void EncodesQos0Publish() {
      byte[] packet = MqttPackets.Publish("a/b", Encoding.UTF8.GetBytes("42"), MqttQos.AtMostOnce, false);
      Assert.Equal(new byte[] { 0x30, 7, 0, 3, (byte)'a', (byte)'/', (byte)'b', (byte)'4', (byte)'2' }, packet);
    }

    [Fact]
    public void EncodesRetainedQos1PublishWithPacketId() {
      byte[] packet = MqttPackets.Publish("t", new byte[] { 9 }, MqttQos.AtLeastOnce, true, 0x1234);
      Assert.Equal(new byte[] { 0x33, 6, 0, 1, (byte)'t', 0x12, 0x34, 9 }, packet);
      MqttPackets.PublishInfo info = MqttPackets.ParsePublish(MqttPackets.Read(new MemoryStream(packet)));
      Assert.Equal("t", info.Topic);
      Assert.True(info.Retain);
      Assert.Equal(MqttQos.AtLeastOnce, info.Qos);
      Assert.Equal(0x1234, info.PacketId);
      Assert.Equal(new byte[] { 9 }, info.Payload);
    }

    [Fact]
    public void EncodesLargePayloadsWithMultiByteLength() {
      byte[] payload = new byte[300];
      byte[] packet = MqttPackets.Publish("t", payload, MqttQos.AtMostOnce, false);
      Assert.Equal(new byte[] { 0x30, 0xAF, 0x02 }, packet.Take(3).ToArray());   // 303 = 0x2F + 2*128
      Assert.Equal(300, MqttPackets.ParsePublish(MqttPackets.Read(new MemoryStream(packet))).Payload.Length);
    }

    [Fact]
    public void PingAndDisconnectAreTwoBytes() {
      Assert.Equal(new byte[] { 0xC0, 0 }, MqttPackets.PingReq());
      Assert.Equal(new byte[] { 0xE0, 0 }, MqttPackets.Disconnect());
    }

    [Theory]
    [InlineData("")]
    [InlineData("a/+/b")]
    [InlineData("a/#")]
    [InlineData("a\0b")]
    public void RejectsInvalidTopicNames(string topic) {
      Assert.Throws<ArgumentException>(() =>
        MqttPackets.Publish(topic, Array.Empty<byte>(), MqttQos.AtMostOnce, false));
    }

    [Fact]
    public void Qos1NeedsAPacketId() {
      Assert.Throws<ArgumentException>(() =>
        MqttPackets.Publish("t", Array.Empty<byte>(), MqttQos.AtLeastOnce, false, 0));
    }

    [Fact]
    public void ReadRejectsMalformedAndOversizedPackets() {
      Assert.Throws<MqttProtocolException>(() =>
        MqttPackets.Read(new MemoryStream(new byte[] { 0x20, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 })));
      Assert.Throws<MqttProtocolException>(() =>
        MqttPackets.Read(new MemoryStream(new byte[] { 0x30, 0x80, 0x80, 0x01 }), maxLength: 1000));
      Assert.Throws<EndOfStreamException>(() =>
        MqttPackets.Read(new MemoryStream(new byte[] { 0x20, 2, 0 })));
    }

    [Fact]
    public void ParsesConnAck() {
      Assert.Equal(0, MqttPackets.ParseConnAck(MqttPackets.Read(new MemoryStream(new byte[] { 0x20, 2, 0, 0 }))));
      Assert.Equal(5, MqttPackets.ParseConnAck(MqttPackets.Read(new MemoryStream(new byte[] { 0x20, 2, 0, 5 }))));
      Assert.Contains("password", MqttPackets.DescribeConnAck(4));
    }
  }

  public class MqttClientTests {

    private static MqttConnectionOptions Options(FakeMqttBroker broker) {
      return new MqttConnectionOptions {
        Host = "127.0.0.1",
        Port = broker.Port,
        ClientId = "ohm-test",
        Timeout = TimeSpan.FromSeconds(3)
      };
    }

    [Fact]
    public void ConnectsPublishesAndDisconnects() {
      using FakeMqttBroker broker = new FakeMqttBroker();
      MqttConnectionOptions options = Options(broker);
      options.Username = "ha";
      options.Password = "secret";
      using MqttClient client = new MqttClient(options);
      client.Connect();
      Assert.True(client.IsConnected);
      client.Publish("ohm/x", "1", MqttQos.AtMostOnce, false);
      client.Publish("ohm/y", "2", MqttQos.AtLeastOnce, true);   // returns after PUBACK
      client.Ping();
      Assert.False(client.PeerClosed());
      client.Disconnect();
      Assert.False(client.IsConnected);

      Assert.True(broker.WaitUntil(b => b.Disconnects == 1));
      FakeMqttBroker.ConnectInfo connect = broker.Locked(b => b.Connects.Single());
      Assert.Equal("ohm-test", connect.ClientId);
      Assert.Equal("ha", connect.Username);
      Assert.Equal("secret", connect.Password);
      Assert.True(connect.CleanSession);
      Assert.Equal("2", broker.Locked(b => b.Retained["ohm/y"]));
      Assert.Equal(1, broker.Locked(b => b.Pings));
    }

    [Fact]
    public void APasswordWithoutUserNameIsNotSent() {
      using FakeMqttBroker broker = new FakeMqttBroker();
      MqttConnectionOptions options = Options(broker);
      options.Password = "orphan";
      using MqttClient client = new MqttClient(options);
      client.Connect();
      FakeMqttBroker.ConnectInfo connect = broker.Locked(b => b.Connects.Single());
      Assert.Null(connect.Username);
      Assert.Null(connect.Password);
    }

    [Fact]
    public void ARefusalThrowsWithTheReason() {
      using FakeMqttBroker broker = new FakeMqttBroker { ConnAckCode = 5 };
      using MqttClient client = new MqttClient(Options(broker));
      MqttConnectException ex = Assert.Throws<MqttConnectException>(() => client.Connect());
      Assert.Equal(5, ex.ReturnCode);
      Assert.False(client.IsConnected);
    }

    [Fact]
    public void AMissingAcknowledgementTimesOut() {
      using FakeMqttBroker broker = new FakeMqttBroker { Acknowledge = false };
      MqttConnectionOptions options = Options(broker);
      options.Timeout = TimeSpan.FromMilliseconds(400);
      using MqttClient client = new MqttClient(options);
      client.Connect();
      Assert.Throws<TimeoutException>(() => client.Publish("t", "x", MqttQos.AtLeastOnce, false));
    }

    [Fact]
    public void NoBrokerFailsQuickly() {
      int port;
      using (FakeMqttBroker broker = new FakeMqttBroker())
        port = broker.Port;   // closed again: nothing listens there now
      (bool ok, string message) = MqttPublisher.TestConnection(new MqttConnectionOptions {
        Host = "127.0.0.1", Port = port, Timeout = TimeSpan.FromSeconds(3)
      });
      Assert.False(ok);
      Assert.Contains("Nothing is listening", message);
    }

    [Fact]
    public void DetectsThatTheBrokerWentAway() {
      using FakeMqttBroker broker = new FakeMqttBroker();
      using MqttClient client = new MqttClient(Options(broker));
      client.Connect();
      broker.DropAll();
      bool closed = false;
      for (int i = 0; i < 100 && !closed; i++) {
        closed = client.PeerClosed();
        System.Threading.Thread.Sleep(20);
      }
      Assert.True(closed);
    }

    private static X509Certificate2 SelfSigned() {
      using RSA rsa = RSA.Create(2048);
      CertificateRequest request = new CertificateRequest("CN=localhost", rsa,
        HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
      SubjectAlternativeNameBuilder names = new SubjectAlternativeNameBuilder();
      names.AddDnsName("localhost");
      request.CertificateExtensions.Add(names.Build());
      using X509Certificate2 certificate = request.CreateSelfSigned(
        DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
      return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
    }

    [Fact]
    public void TlsValidatesTheBrokerCertificateByDefault() {
      using X509Certificate2 certificate = SelfSigned();
      using FakeMqttBroker broker = new FakeMqttBroker(certificate);
      (bool ok, string message) = MqttPublisher.TestConnection(new MqttConnectionOptions {
        Host = "localhost", Port = broker.Port, UseTls = true, Timeout = TimeSpan.FromSeconds(5)
      });
      Assert.False(ok);   // a self-signed certificate Windows does not trust
      Assert.Contains("TLS", message);
    }

    [Fact]
    public void TlsConnectsWhenTheCertificateIsAccepted() {
      using X509Certificate2 certificate = SelfSigned();
      using FakeMqttBroker broker = new FakeMqttBroker(certificate);
      MqttConnectionOptions options = new MqttConnectionOptions {
        Host = "localhost", Port = broker.Port, UseTls = true, Timeout = TimeSpan.FromSeconds(5),
        Username = "u", Password = "p",
        CertificateValidation = (sender, cert, chain, errors) =>
          cert != null && cert.GetCertHashString() == certificate.GetCertHashString()
      };
      using MqttClient client = new MqttClient(options);
      client.Connect();
      client.Publish("secure/topic", "ok", MqttQos.AtLeastOnce, true);
      client.Disconnect();
      Assert.Equal("ok", broker.Locked(b => b.Retained["secure/topic"]));
      Assert.Equal("p", broker.Locked(b => b.Connects.Single().Password));
    }
  }

  public class MqttPublisherTests {

    private static SensorSample Cpu(float? value, string id = "/intelcpu/0/temperature/0",
      string name = "CPU Package", SensorType type = SensorType.Temperature) {
      return new SensorSample("/intelcpu/0", "Intel Core i7-14700KF", HardwareType.CPU,
        id, name, type, value);
    }

    private static MqttPublisherOptions Options(FakeMqttBroker broker) {
      return new MqttPublisherOptions {
        Connection = new MqttConnectionOptions {
          Host = "127.0.0.1", Port = broker.Port, ClientId = "ohm-test",
          Timeout = TimeSpan.FromSeconds(3), KeepAliveSeconds = 60
        },
        TopicPrefix = "ohm",
        DiscoveryPrefix = "homeassistant",
        NodeId = "testpc",
        SoftwareVersion = "9.9.9",
        MinBackoff = TimeSpan.FromMilliseconds(50),
        MaxBackoff = TimeSpan.FromMilliseconds(200)
      };
    }

    [Fact]
    public void AnnouncesPublishesAndGoesOfflineOnStop() {
      using FakeMqttBroker broker = new FakeMqttBroker();
      using MqttPublisher publisher = new MqttPublisher(Options(broker));
      publisher.Start();
      Assert.True(broker.WaitUntil(b => b.Retained.GetValueOrDefault("ohm/testpc/availability") == "online"));
      Assert.Equal(MqttPublisherState.Connected, publisher.State);
      Assert.Contains("Connected", publisher.Status);

      FakeMqttBroker.ConnectInfo connect = broker.Locked(b => b.Connects.Single());
      Assert.Equal("ohm/testpc/availability", connect.WillTopic);
      Assert.Equal("offline", connect.WillPayload);
      Assert.True(connect.WillRetain);

      publisher.Submit(new[] { Cpu(62.5f), Cpu(35f, "/intelcpu/0/load/0", "CPU Total", SensorType.Load) });
      Assert.True(broker.WaitUntil(b => b.Publishes.Any(p => p.Topic == "ohm/testpc/intelcpu_0_load_0")));

      string config = broker.Locked(b => b.Retained["homeassistant/sensor/testpc/intelcpu_0_temperature_0/config"]);
      using (JsonDocument doc = JsonDocument.Parse(config)) {
        Assert.Equal("ohm/testpc/intelcpu_0_temperature_0", doc.RootElement.GetProperty("state_topic").GetString());
      }
      MqttPackets.PublishInfo state = broker.Locked(b =>
        b.Publishes.Last(p => p.Topic == "ohm/testpc/intelcpu_0_temperature_0"));
      Assert.Equal("62.5", state.PayloadText);
      Assert.False(state.Retain);
      Assert.Equal(MqttQos.AtMostOnce, state.Qos);

      // Discovery is sent once per connection, states every time.
      publisher.Submit(new[] { Cpu(63f), Cpu(36f, "/intelcpu/0/load/0", "CPU Total", SensorType.Load) });
      Assert.True(broker.WaitUntil(b => b.Publishes.Any(p => p.PayloadText == "63")));
      Assert.Equal(1, broker.Locked(b => b.Publishes.Count(p => p.Topic.EndsWith("intelcpu_0_temperature_0/config"))));

      publisher.Stop(TimeSpan.FromSeconds(3));
      Assert.Equal("offline", broker.Locked(b => b.Retained["ohm/testpc/availability"]));
      Assert.Equal(1, broker.Locked(b => b.Disconnects));
      Assert.Equal(MqttPublisherState.Stopped, publisher.State);
    }

    [Fact]
    public void SkipsMissingValuesButStillAnnounces() {
      using FakeMqttBroker broker = new FakeMqttBroker();
      using MqttPublisher publisher = new MqttPublisher(Options(broker));
      publisher.Start();
      Assert.True(broker.WaitUntil(b => b.Connects.Count == 1));
      publisher.Submit(new[] { Cpu(null), Cpu(float.NaN, "/intelcpu/0/power/0", "CPU Package", SensorType.Power) });
      Assert.True(broker.WaitUntil(b => b.Retained.ContainsKey("homeassistant/sensor/testpc/intelcpu_0_power_0/config")));
      Assert.DoesNotContain(broker.Locked(b => b.Publishes.ToList()), p => p.Topic == "ohm/testpc/intelcpu_0_power_0");
    }

    [Fact]
    public void RemovesSensorsThatAreNoLongerChosen() {
      using FakeMqttBroker broker = new FakeMqttBroker();
      using MqttPublisher publisher = new MqttPublisher(Options(broker));
      publisher.Start();
      Assert.True(broker.WaitUntil(b => b.Connects.Count == 1));
      publisher.Submit(new[] { Cpu(50f), Cpu(10f, "/intelcpu/0/load/0", "CPU Total", SensorType.Load) });
      Assert.True(broker.WaitUntil(b => b.Retained.ContainsKey("homeassistant/sensor/testpc/intelcpu_0_load_0/config")));
      publisher.Submit(new[] { Cpu(51f) });
      Assert.True(broker.WaitUntil(b => !b.Retained.ContainsKey("homeassistant/sensor/testpc/intelcpu_0_load_0/config")));
      Assert.True(broker.Locked(b => b.Retained.ContainsKey("homeassistant/sensor/testpc/intelcpu_0_temperature_0/config")));
    }

    [Fact]
    public void ReconnectsAfterTheBrokerDropsAndAnnouncesAgain() {
      using FakeMqttBroker broker = new FakeMqttBroker();
      using MqttPublisher publisher = new MqttPublisher(Options(broker));
      publisher.Start();
      Assert.True(broker.WaitUntil(b => b.Connects.Count == 1));
      publisher.Submit(new[] { Cpu(40f) });
      Assert.True(broker.WaitUntil(b => b.Publishes.Any(p => p.PayloadText == "40")));

      broker.DropAll();
      // The broker publishes the will for the dropped connection...
      Assert.True(broker.WaitUntil(b => b.Publishes.Any(p => p.Topic == "ohm/testpc/availability" && p.PayloadText == "offline")));
      // ...and the publisher notices, reconnects and is online again.
      Assert.True(broker.WaitUntil(b => b.Connects.Count >= 2, 10000));
      Assert.True(broker.WaitUntil(b => b.Retained["ohm/testpc/availability"] == "online"));

      int configsBefore = broker.Locked(b => b.Publishes.Count(p => p.Topic.EndsWith("/config")));
      publisher.Submit(new[] { Cpu(41f) });
      Assert.True(broker.WaitUntil(b => b.Publishes.Any(p => p.PayloadText == "41")));
      Assert.True(broker.Locked(b => b.Publishes.Count(p => p.Topic.EndsWith("/config"))) > configsBefore);
    }

    [Fact]
    public void KeepsRetryingWhileTheBrokerRefuses() {
      using FakeMqttBroker broker = new FakeMqttBroker { ConnAckCode = 4 };
      using MqttPublisher publisher = new MqttPublisher(Options(broker));
      publisher.Start();
      Assert.True(broker.WaitUntil(b => b.Connects.Count >= 3, 10000));
      Assert.True(SpinWait(() => publisher.State == MqttPublisherState.Waiting));
      Assert.Contains("Wrong user name or password", publisher.Status);
      broker.ConnAckCode = 0;
      Assert.True(SpinWait(() => publisher.State == MqttPublisherState.Connected, 10000));
    }

    [Fact]
    public void StatusNeverContainsThePassword() {
      using FakeMqttBroker broker = new FakeMqttBroker { ConnAckCode = 5 };
      MqttPublisherOptions options = Options(broker);
      options.Connection.Username = "user";
      options.Connection.Password = "hunter2-very-secret";
      using MqttPublisher publisher = new MqttPublisher(options);
      List<string> statuses = new List<string>();
      publisher.StatusChanged += delegate { lock (statuses) statuses.Add(publisher.Status); };
      publisher.Start();
      Assert.True(broker.WaitUntil(b => b.Connects.Count >= 2, 10000));
      publisher.Stop(TimeSpan.FromSeconds(3));
      lock (statuses) {
        Assert.NotEmpty(statuses);
        Assert.DoesNotContain(statuses, s => s.Contains("hunter2"));
      }
    }

    [Fact]
    public void SubmitNeverBlocksEvenWithoutABroker() {
      MqttPublisherOptions options = new MqttPublisherOptions {
        Connection = new MqttConnectionOptions { Host = "127.0.0.1", Port = 1, Timeout = TimeSpan.FromSeconds(5) }
      };
      using MqttPublisher publisher = new MqttPublisher(options);
      publisher.Start();
      System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
      for (int i = 0; i < 1000; i++)
        publisher.Submit(new[] { Cpu(i) });
      Assert.True(watch.ElapsedMilliseconds < 500);
      publisher.Stop(TimeSpan.FromSeconds(3));
    }

    private static bool SpinWait(Func<bool> condition, int milliseconds = 5000) {
      long deadline = Environment.TickCount64 + milliseconds;
      while (Environment.TickCount64 < deadline) {
        if (condition())
          return true;
        System.Threading.Thread.Sleep(10);
      }
      return condition();
    }
  }

  public class HomeAssistantDiscoveryTests {

    [Fact]
    public void ConfigDescribesTheSensorAndItsDevice() {
      SensorSample sample = new SensorSample("/gpu-nvidia/0", "NVIDIA GeForce RTX 3070",
        HardwareType.GpuNvidia, "/gpu-nvidia/0/temperature/0", "GPU Core", SensorType.Temperature, 61f);
      byte[] json = HomeAssistantDiscovery.Config(sample, "gaming_pc", "openhardwaremonitor", "0.15.0", 60);
      using JsonDocument doc = JsonDocument.Parse(json);
      JsonElement root = doc.RootElement;
      Assert.Equal("GPU Core", root.GetProperty("name").GetString());
      Assert.Equal("gaming_pc_gpu_nvidia_0_temperature_0", root.GetProperty("unique_id").GetString());
      Assert.Equal("openhardwaremonitor/gaming_pc/gpu_nvidia_0_temperature_0", root.GetProperty("state_topic").GetString());
      Assert.Equal("openhardwaremonitor/gaming_pc/availability", root.GetProperty("availability_topic").GetString());
      Assert.Equal("temperature", root.GetProperty("device_class").GetString());
      Assert.Equal("°C", root.GetProperty("unit_of_measurement").GetString());
      Assert.Equal("measurement", root.GetProperty("state_class").GetString());
      Assert.Equal(60, root.GetProperty("expire_after").GetInt32());
      JsonElement device = root.GetProperty("device");
      Assert.Equal("gaming_pc_gpu_nvidia_0", device.GetProperty("identifiers")[0].GetString());
      Assert.Equal("NVIDIA GeForce RTX 3070", device.GetProperty("name").GetString());
      Assert.Equal("Graphics card", device.GetProperty("model").GetString());
      Assert.Equal("0.15.0", root.GetProperty("origin").GetProperty("sw_version").GetString());
    }

    [Fact]
    public void NamesAreEscapedJson() {
      SensorSample sample = new SensorSample("/x", "Quote \" and \\ <script>", HardwareType.CPU,
        "/x/load/0", "Line\nbreak", SensorType.Load, 1f);
      using JsonDocument doc = JsonDocument.Parse(HomeAssistantDiscovery.Config(sample, "n", "p", "", 0));
      Assert.Equal("Line\nbreak", doc.RootElement.GetProperty("name").GetString());
      Assert.Equal("Quote \" and \\ <script>", doc.RootElement.GetProperty("device").GetProperty("name").GetString());
      Assert.False(doc.RootElement.TryGetProperty("expire_after", out _));
      Assert.False(doc.RootElement.TryGetProperty("device_class", out _));
      Assert.Equal("%", doc.RootElement.GetProperty("unit_of_measurement").GetString());
    }

    [Fact]
    public void UnitsMatchHomeAssistantDeviceClasses() {
      Assert.Equal(("data_size", "GiB"), Pair(SensorType.Data));
      Assert.Equal(("data_size", "MiB"), Pair(SensorType.SmallData));
      Assert.Equal(("data_rate", "MiB/s"), Pair(SensorType.Throughput));
      Assert.Equal(("power", "W"), Pair(SensorType.Power));
      Assert.Equal(("frequency", "MHz"), Pair(SensorType.Clock));
      Assert.Equal(("energy_storage", "Wh"), Pair(SensorType.Energy));
      Assert.Equal((null, "RPM"), Pair(SensorType.Fan));
      // Every type has a kind with a sensible precision.
      foreach (SensorType type in Enum.GetValues<SensorType>())
        Assert.InRange(HomeAssistantDiscovery.KindOf(type).Precision, 0, 3);
    }

    private static (string?, string?) Pair(SensorType type) {
      HomeAssistantKind kind = HomeAssistantDiscovery.KindOf(type);
      return (kind.DeviceClass, kind.Unit);
    }

    [Fact]
    public void StatesArePlainNumbersInTheAdvertisedUnit() {
      Assert.Equal("45.3", HomeAssistantDiscovery.FormatState(SensorType.Temperature, 45.3f));
      Assert.Equal("1.235", HomeAssistantDiscovery.FormatState(SensorType.Voltage, 1.2345f));
      Assert.Equal("52.5", HomeAssistantDiscovery.FormatState(SensorType.Energy, 52500f));   // mWh to Wh
      Assert.Equal("-3", HomeAssistantDiscovery.FormatState(SensorType.Temperature, -3f));
      Assert.Equal("1200", HomeAssistantDiscovery.FormatState(SensorType.Fan, 1200f));
    }

    [Fact]
    public void TopicsFollowTheDiscoveryLayout() {
      Assert.Equal("homeassistant/sensor/pc/cpu_0_load_0/config",
        HomeAssistantDiscovery.ConfigTopic("homeassistant", "pc", "cpu_0_load_0"));
      Assert.Equal("ohm/pc/availability", HomeAssistantDiscovery.AvailabilityTopic("ohm", "pc"));
    }
  }

  public class IntegrationSettingsTests {

    private sealed class MemorySettings : ISettings {
      public readonly Dictionary<string, string> Values = new Dictionary<string, string>();
      public bool Contains(string name) => Values.ContainsKey(name);
      public void SetValue(string name, string value) => Values[name] = value;
      public string GetValue(string name, string value) => Values.TryGetValue(name, out string? v) ? v : value;
      public void Remove(string name) => Values.Remove(name);
    }

    [Fact]
    public void EverythingIsOffByDefault() {
      IntegrationSettings settings = new IntegrationSettings(new MemorySettings());
      Assert.False(settings.MqttEnabled);
      Assert.False(settings.RtssEnabled);
      Assert.False(settings.MqttTls);
      Assert.Equal(1883, settings.MqttPort);
      Assert.Equal("", settings.MqttHost);
      Assert.Null(settings.MqttPassword);
      Assert.Empty(settings.MqttSensors);
      Assert.Equal(10, settings.MqttIntervalSeconds);
      Assert.Equal("homeassistant", settings.MqttDiscoveryPrefix);
    }

    [Fact]
    public void ThePasswordIsStoredEncryptedOnly() {
      MemorySettings store = new MemorySettings();
      IntegrationSettings settings = new IntegrationSettings(store);
      settings.MqttPassword = "correct horse battery staple";
      string stored = store.Values[IntegrationSettings.MqttPasswordKey];
      Assert.StartsWith("dpapi:", stored);
      Assert.DoesNotContain("horse", stored);
      Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes("correct horse battery staple")), stored);
      Assert.Equal("correct horse battery staple", settings.MqttPassword);
      Assert.True(settings.HasMqttPassword);

      settings.MqttPassword = null;
      Assert.Equal("", store.Values[IntegrationSettings.MqttPasswordKey]);
      Assert.False(settings.HasMqttPassword);
    }

    [Fact]
    public void DamagedOrForeignBlobsDecryptToNothing() {
      Assert.Null(SecretProtector.Unprotect("dpapi:not-base64!"));
      Assert.Null(SecretProtector.Unprotect("dpapi:" + Convert.ToBase64String(new byte[] { 1, 2, 3, 4 })));
      Assert.Null(SecretProtector.Unprotect("plaintext"));
    }

    [Fact]
    public void BuildsPublisherOptions() {
      IntegrationSettings settings = new IntegrationSettings(new MemorySettings()) {
        MqttHost = " broker.lan ",
        MqttTls = true,
        MqttUsername = "ha",
        MqttPassword = "pw",
        MqttTopicPrefix = "/home/+pc/",
        MqttNodeId = "Gaming PC #1",
        MqttIntervalSeconds = 30
      };
      MqttPublisherOptions options = settings.CreatePublisherOptions("1.0");
      Assert.Equal("broker.lan", options.Connection.Host);
      Assert.Equal(8883, options.Connection.Port);   // the TLS default
      Assert.True(options.Connection.UseTls);
      Assert.Equal("ha", options.Connection.Username);
      Assert.Equal("pw", options.Connection.Password);
      Assert.Equal("home/pc", options.TopicPrefix);
      Assert.Equal("gaming_pc_1", options.NodeId);
      Assert.Equal("ohm-gaming_pc_1", options.Connection.ClientId);
      Assert.Equal(30, options.IntervalSeconds);
    }

    [Fact]
    public void NoUserNameMeansNoCredentials() {
      IntegrationSettings settings = new IntegrationSettings(new MemorySettings()) { MqttPassword = "pw" };
      MqttPublisherOptions options = settings.CreatePublisherOptions("1.0");
      Assert.Null(options.Connection.Username);
      Assert.Null(options.Connection.Password);
    }

    [Fact]
    public void ClientIdsFitMqtt311Limits() {
      Assert.Equal(23, IntegrationSettings.ClientIdFor("a_really_long_computer_name_here").Length);
    }

    [Fact]
    public void ParsesSensorLists() {
      Assert.Equal(new[] { "/a/0", "/b/1" },
        IntegrationDefaults.ParseIdentifiers(" /a/0 ,/b/1;/a/0\nnot-an-id"));
      Assert.Empty(IntegrationDefaults.ParseIdentifiers(null));
    }

    [Theory]
    [InlineData(HardwareType.CPU, SensorType.Temperature, "CPU Package", true)]
    [InlineData(HardwareType.CPU, SensorType.Temperature, "CPU Core #3", false)]
    [InlineData(HardwareType.CPU, SensorType.Temperature, "CPU Core #3 Distance to TjMax", false)]
    [InlineData(HardwareType.CPU, SensorType.Load, "CPU Total", true)]
    [InlineData(HardwareType.CPU, SensorType.Load, "CPU Core #1", false)]
    [InlineData(HardwareType.CPU, SensorType.Power, "CPU Package", true)]
    [InlineData(HardwareType.CPU, SensorType.Clock, "CPU Core #1", false)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Temperature, "GPU Hot Spot", true)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Power, "GPU Power Limit", false)]
    [InlineData(HardwareType.GpuAti, SensorType.Load, "GPU Core", true)]
    [InlineData(HardwareType.SuperIO, SensorType.Fan, "Fan #2", true)]
    [InlineData(HardwareType.SuperIO, SensorType.Voltage, "Vcore", false)]
    [InlineData(HardwareType.RAM, SensorType.Data, "Used Memory", true)]
    [InlineData(HardwareType.HDD, SensorType.Load, "Used Space", true)]
    public void DefaultMqttSetIsTheDashboardReadings(HardwareType hardware, SensorType type,
      string name, bool expected) {
      Assert.Equal(expected, IntegrationDefaults.IsMqttDefault(hardware, type, name, false));
    }

    [Fact]
    public void HiddenSensorsAreNeverDefaults() {
      Assert.False(IntegrationDefaults.IsMqttDefault(HardwareType.SuperIO, SensorType.Fan, "Fan #1", true));
    }
  }
}
