# Stress tests, benchmarks and certificates

How the Test page's engine (`Hardware/Stress`) works, so its results can be
trusted and compared.

**Experimental.** So far the stability tests have only been run on a healthy
PC: no run has yet caught a real fault, such as an unstable overclock or a bad
memory module. Until one has, the Test page and every new certificate (its
data, page and image) say *experimental*. Certificates written by 1.1.2 and
earlier have no mark and still verify.

## Stability tests

Every test checks results, not only heat. A wrong result means the system
is not stable at its current settings.

- **Processor** — one worker per logical processor, pinned to it, at
  below-normal priority (the desktop stays responsive).
  - *Small*: 128-bit fused multiply-adds with a 64 KiB table in the caches; the highest clocks.
  - *Medium*: integer hashing, dependent loads and floating point over 4 MiB per thread.
  - *Extreme*: the widest vectors the processor has (AVX-512, else AVX2 + FMA3, else SSE2).
  - Each work unit computes a 64-bit result from a seed. Two different cores
    compute the reference results before the load starts and must agree. A
    worker result that differs is computed again on a third core, which
    decides whether the worker's core or the reference was wrong, so an error
    names the right core ("P-Core #3 (logical processor 4)").
- **Processor, core by core** — one core at a time (one thread by default,
  both SMT threads as an option) for *Duration / cores* (at least 10 s) or a
  set time, round and round. A core that fails is marked and skipped on later
  rounds. This finds the single unstable core when undervolting or tuning
  Curve Optimizer.
- **Memory** — a share of the free memory (75 % by default) in native blocks:
  walking ones and zeros, random data, moving inversions and address in
  address. Every word of every pass is checked; an error gives the offset into
  the tested memory and the wrong bits.
- **Graphics card** — Direct3D 11 compute: long multiply-add chains, each seed
  computed by many threads across the card and compared copy by copy, with a
  sample re-computed on the processor using the card's rounding. Most of the
  free video memory is written with patterns and checked (on integrated
  graphics, which uses the computer's RAM, at most a quarter of its budget
  and 2 GiB). Each dispatch is kept near 40 ms, far below the Windows GPU
  watchdog (2 s). If Windows resets the graphics driver during the test, the
  result says so and suggests a re-run: Windows resets it for every program
  when one of them hangs the card, so a single reset is no verdict on it.
- **Power** — the processor (Extreme) and graphics card tests together.

During every run the engine samples the sensors once a second, notes
throttling from the limit sensors, and reads the System event log for Windows
hardware error records (WHEA-Logger). An uncorrected error, or a corrected
processor, cache, memory or machine-check error, fails the run. A corrected
error that a device reports (PCI Express, event 17) is listed as a note naming
the device, not a failure; the note says so when the device reported clearly
more errors during the run than in the same time before it.

**Safety stops** (it never writes to hardware): the processor above its
TjMax (TjMax + 1, else 95 °C when TjMax is unknown; your own limit wins) for
5 s; the graphics card at 90 °C or its hot spot at 105 °C for 2 s; a processor or graphics card fan that was spinning under load
reading 0 RPM for 3 s; a temperature that could be read at the start and then
cannot be read for 5 s.

A modern processor runs at TjMax by design and slows itself to stay there, so
that is reported, not stopped: the result and the certificate give the **time
at thermal limit** (at or above TjMax − 1, or with the thermal throttling
flag on) and, when it was long, say plainly that the cooling is at its limit.
Without full sensor access the processor temperature is not measured; the
result and certificate then say there was no temperature safety limit for the
processor, never "no safety limit reached".

## Benchmarks

- **Processor score**: 1000 points is one thread of the reference machine,
  an Intel Core i7-14700KF performance core at stock settings with
  DDR4-3200 (640 units a second of the fixed mixed unit,
  `CpuKernels.RunBenchmarkUnit`, measured in November 2026). The
  multi-thread score adds every thread on the same scale.
- **Memory**: read, write (non-temporal stores) and copy in GB/s (10⁹ bytes;
  copy counts each byte copied once) over up to 1 GB; latency by pointer
  chasing through one random cycle over 256 MB, including the page-table walks
  that random access over that much memory needs with 4 KiB pages.
- **Graphics card**: FP32 GFLOPS of the verified multiply-add shader, on the
  card with the most dedicated video memory (a discrete card before
  integrated graphics).

The benchmark watches the same temperature safety stops as a stability test
while it runs and stops with the reason when one holds.
- **Storage**: a temporary file (default 1 GiB, 256 MiB–4 GiB) opened without
  the Windows cache, filled with random data, then sequential 1 MiB at queue
  depth 8 and random 4 KiB at queue depths 32 and 1, about 5 s each. MB/s use
  10⁶ bytes. The file is opened delete-on-close and old files are removed at
  the start.

Results are kept in `benchmarks.json`; every finished stability run is kept
in `stress-history.json` with the BIOS version and memory speed at the time.

## Certificates

A passed run of 30 minutes or more (processor, memory, graphics card, power;
core by core when every core passed) is saved under `Certificates\` as JSON,
a self-contained HTML page and a PNG. The checksum is SHA-256 over the
certificate's canonical JSON. It shows whether a file was changed after it
was written. It is not a signature and cannot prove who made the file.
