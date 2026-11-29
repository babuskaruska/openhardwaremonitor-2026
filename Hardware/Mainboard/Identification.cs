/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2012-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  The manufacturer patterns and the board name table are generated from
  LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/Identification.cs.

*/

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Mainboard {
  internal static class Identification {

    public static Manufacturer GetManufacturer(string name) {
      if (string.IsNullOrWhiteSpace(name))
        return Manufacturer.Unknown;

      // SMBIOS strings are sometimes padded with trailing spaces.
      name = name.Trim();
      switch (name) {
        case var _ when name.IndexOf("abit.com.tw", StringComparison.OrdinalIgnoreCase) > -1:
          return Manufacturer.Abit;
        case var _ when name.StartsWith("Acer", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Acer;
        case var _ when name.StartsWith("AMD", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.AMD;
        case var _ when name.Equals("Alienware", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Alienware;
        case var _ when name.StartsWith("AOpen", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.AOpen;
        case var _ when name.StartsWith("Apple", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Apple;
        case var _ when name.Equals("ASRock", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.ASRock;
        case var _ when name.StartsWith("ASUSTeK", StringComparison.OrdinalIgnoreCase):
        case var _ when name.StartsWith("ASUS ", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.ASUS;
        case var _ when name.StartsWith("Biostar", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Biostar;
        case var _ when name.StartsWith("Clevo", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Clevo;
        case var _ when name.StartsWith("Dell", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Dell;
        case var _ when name.Equals("DFI", StringComparison.OrdinalIgnoreCase):
        case var _ when name.StartsWith("DFI Inc", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.DFI;
        case var _ when name.Equals("ECS", StringComparison.OrdinalIgnoreCase):
        case var _ when name.StartsWith("ELITEGROUP", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.ECS;
        case var _ when name.Equals("EPoX COMPUTER CO., LTD", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.EPoX;
        case var _ when name.StartsWith("EVGA", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.EVGA;
        case var _ when name.Equals("FIC", StringComparison.OrdinalIgnoreCase):
        case var _ when name.StartsWith("First International Computer", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.FIC;
        case var _ when name.Equals("Foxconn", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Foxconn;
        case var _ when name.StartsWith("Framework", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Framework;
        case var _ when name.StartsWith("Fujitsu", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Fujitsu;
        case var _ when name.StartsWith("Gigabyte", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Gigabyte;
        case var _ when name.StartsWith("Hewlett-Packard", StringComparison.OrdinalIgnoreCase):
        case var _ when name.Equals("HP", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.HP;
        case var _ when name.Equals("IBM", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.IBM;
        case var _ when name.Equals("Intel", StringComparison.OrdinalIgnoreCase):
        case var _ when name.StartsWith("Intel Corp", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Intel;
        case var _ when name.StartsWith("Jetway", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Jetway;
        case var _ when name.StartsWith("Lenovo", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Lenovo;
        case var _ when name.Equals("LattePanda", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.LattePanda;
        case var _ when name.StartsWith("Medion", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Medion;
        case var _ when name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Microsoft;
        case var _ when name.StartsWith("Micro-Star International", StringComparison.OrdinalIgnoreCase):
        case var _ when name.Equals("MSI", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.MSI;
        case var _ when name.StartsWith("NEC ", StringComparison.OrdinalIgnoreCase):
        case var _ when name.Equals("NEC", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.NEC;
        case var _ when name.StartsWith("Pegatron", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Pegatron;
        case var _ when name.StartsWith("Samsung", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Samsung;
        case var _ when name.StartsWith("Sapphire", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Sapphire;
        case var _ when name.StartsWith("Shuttle", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Shuttle;
        case var _ when name.StartsWith("Sony", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Sony;
        case var _ when name.StartsWith("Supermicro", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Supermicro;
        case var _ when name.StartsWith("Toshiba", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Toshiba;
        case var _ when name.Equals("XFX", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.XFX;
        case var _ when name.StartsWith("Zotac", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Zotac;
        // Spellings seen in Open Hardware Monitor reports.
        case var _ when name.StartsWith("Gateway", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Gateway;
        case var _ when name.StartsWith("Hewleet-Packard", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.HP;
        case var _ when name.Equals("Intel.", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.Intel;
        case var _ when name.StartsWith("Micro-Star", StringComparison.OrdinalIgnoreCase):
        case var _ when name.StartsWith("Micro Star", StringComparison.OrdinalIgnoreCase):
          return Manufacturer.MSI;
        default:
          return Manufacturer.Unknown;
      }
    }

    // SMBIOS board product names, compared without regard to case.
    private static readonly Dictionary<string, Model> models =
      new Dictionary<string, Model>(StringComparer.OrdinalIgnoreCase) {
      { "TUF GAMING B850-BTF WIFI W", Model.TUF_GAMING_B850_BTF_WIFI_W },
      { "TUF GAMING B850M-PLUS II", Model.TUF_GAMING_B850M_PLUS_II },
      { "TUF GAMING X870-PRO WIFI7 W NEO", Model.TUF_GAMING_X870_PRO_WIFI7_W_NEO },
      { "MPG Z390 GAMING EDGE AC (MS-7B17)", Model.Z390_GAMING_EDGE_AC },
      { "X870 AORUS ELITE WIFI7", Model.X870_AORUS_ELITE_WIFI7 },
      { "X870 AORUS ELITE WIFI7 ICE", Model.X870_AORUS_ELITE_WIFI7_ICE },
      { "880GMH/USB3", Model._880GMH_USB3 },
      { "B85M-DGS", Model.B85M_DGS },
      { "ASRock AOD790GX/128M", Model.AOD790GX_128M },
      { "AB350 Pro4", Model.AB350_Pro4 },
      { "AB350M Pro4", Model.AB350M_Pro4 },
      { "AB350M", Model.AB350M },
      { "B450 Steel Legend", Model.B450_Steel_Legend },
      { "B450M Steel Legend", Model.B450M_Steel_Legend },
      { "B450 Pro4", Model.B450_Pro4 },
      { "B450M Pro4", Model.B450M_Pro4 },
      { "B450M Pro4 R2.0", Model.B450M_Pro4_R2_0 },
      { "B550M Pro4", Model.B550M_Pro4 },
      { "Fatal1ty AB350 Gaming K4", Model.Fatal1ty_AB350_Gaming_K4 },
      { "AB350M-HDV", Model.AB350M_HDV },
      { "X399 Phantom Gaming 6", Model.X399_Phantom_Gaming_6 },
      { "A320M-HDV", Model.A320M_HDV },
      { "P55 Deluxe", Model.P55_Deluxe },
      { "Crosshair III Formula", Model.CROSSHAIR_III_FORMULA },
      { "ROG CROSSHAIR VIII HERO", Model.ROG_CROSSHAIR_VIII_HERO },
      { "ROG CROSSHAIR VIII HERO (WI-FI)", Model.ROG_CROSSHAIR_VIII_HERO_WIFI },
      { "ROG CROSSHAIR VIII DARK HERO", Model.ROG_CROSSHAIR_VIII_DARK_HERO },
      { "ROG CROSSHAIR X870E HERO BTF", Model.ROG_CROSSHAIR_X870E_HERO_BTF },
      { "ROG CROSSHAIR VIII FORMULA", Model.ROG_CROSSHAIR_VIII_FORMULA },
      { "ROG CROSSHAIR VIII IMPACT", Model.ROG_CROSSHAIR_VIII_IMPACT },
      { "PRIME B650-PLUS", Model.PRIME_B650_PLUS },
      { "ROG CROSSHAIR X670E EXTREME", Model.ROG_CROSSHAIR_X670E_EXTREME },
      { "ROG CROSSHAIR X670E HERO", Model.ROG_CROSSHAIR_X670E_HERO },
      { "ROG CROSSHAIR X670E GENE", Model.ROG_CROSSHAIR_X670E_GENE },
      { "PROART X670E-CREATOR WIFI", Model.PROART_X670E_CREATOR_WIFI },
      { "M2N-SLI DELUXE", Model.M2N_SLI_Deluxe },
      { "M4A79XTD EVO", Model.M4A79XTD_EVO },
      { "P5W DH Deluxe", Model.P5W_DH_Deluxe },
      { "P6T", Model.P6T },
      { "P6X58D-E", Model.P6X58D_E },
      { "P8P67", Model.P8P67 },
      { "P8P67 REV 3.1", Model.P8P67 },
      { "P8P67 EVO", Model.P8P67_EVO },
      { "P8P67 PRO", Model.P8P67_PRO },
      { "P8P67-M PRO", Model.P8P67_M_PRO },
      { "P8Z77-V", Model.P8Z77_V },
      { "P9X79", Model.P9X79 },
      { "Rampage Extreme", Model.RAMPAGE_EXTREME },
      { "Rampage II GENE", Model.RAMPAGE_II_GENE },
      { "LP BI P45-T2RS Elite", Model.LP_BI_P45_T2RS_Elite },
      { "ROG STRIX B550-F GAMING (WI-FI)", Model.ROG_STRIX_B550_F_GAMING_WIFI },
      { "ROG STRIX X470-I GAMING", Model.ROG_STRIX_X470_I },
      { "ROG STRIX B450-F GAMING", Model.ROG_STRIX_B450_F_GAMING },
      { "ROG STRIX B550-E GAMING", Model.ROG_STRIX_B550_E_GAMING },
      { "ROG STRIX B550-I GAMING", Model.ROG_STRIX_B550_I_GAMING },
      { "ROG STRIX B760-I GAMING WIFI", Model.ROG_STRIX_B760_I_GAMING_WIFI },
      { "ROG STRIX X570-E GAMING", Model.ROG_STRIX_X570_E_GAMING },
      { "ROG STRIX X570-E GAMING WIFI II", Model.ROG_STRIX_X570_E_GAMING_WIFI_II },
      { "ROG STRIX X570-I GAMING", Model.ROG_STRIX_X570_I_GAMING },
      { "ROG STRIX X570-F GAMING", Model.ROG_STRIX_X570_F_GAMING },
      { "LP DK P55-T3eH9", Model.LP_DK_P55_T3EH9 },
      { "A890GXM-A", Model.A890GXM_A },
      { "X58 SLI Classified", Model.X58_SLI_Classified },
      { "132-BL-E758", Model.X58_3X_SLI },
      { "965P-S3", Model._965P_S3 },
      { "EP45-DS3R", Model.EP45_DS3R },
      { "EP45-UD3R", Model.EP45_UD3R },
      { "EX58-UD5", Model.EX58_UD5 },
      { "EX58-EXTREME", Model.EX58_EXTREME },
      { "EX58-UD3R", Model.EX58_UD3R },
      { "G41M-Combo", Model.G41M_COMBO },
      { "G41MT-S2", Model.G41MT_S2 },
      { "G41MT-S2P", Model.G41MT_S2P },
      { "970A-DS3P", Model._970A_DS3P },
      { "970A-DS3P FX", Model._970A_DS3P },
      { "GA-970A-UD3", Model._970A_UD3 },
      { "GA-MA770T-UD3", Model.MA770T_UD3 },
      { "GA-MA770T-UD3P", Model.MA770T_UD3P },
      { "GA-MA785GM-US2H", Model.MA785GM_US2H },
      { "GA-MA785GMT-UD2H", Model.MA785GMT_UD2H },
      { "GA-MA78LM-S2H", Model.MA78LM_S2H },
      { "GA-MA790X-UD3P", Model.MA790X_UD3P },
      { "GA-MA790X-DS4", Model.MA790X_DS4 },
      { "H55-USB3", Model.H55_USB3 },
      { "H55N-USB3", Model.H55N_USB3 },
      { "H61M-DGS", Model.H61M_DGS },
      { "H61M-DS2 REV 1.2", Model.H61M_DS2_REV_1_2 },
      { "H61M-USB3-B3 REV 2.0", Model.H61M_USB3_B3_REV_2_0 },
      { "H67A-UD3H-B3", Model.H67A_UD3H_B3 },
      { "H67A-USB3-B3", Model.H67A_USB3_B3 },
      { "H97-D3H-CF", Model.H97_D3H },
      { "H81M-HD3", Model.H81M_HD3 },
      { "B75M-D3H", Model.B75M_D3H },
      { "P35-DS3", Model.P35_DS3 },
      { "P35-DS3L", Model.P35_DS3L },
      { "P55-UD4", Model.P55_UD4 },
      { "P55A-UD3", Model.P55A_UD3 },
      { "P55M-UD4", Model.P55M_UD4 },
      { "P67A-UD3-B3", Model.P67A_UD3_B3 },
      { "P67A-UD3R-B3", Model.P67A_UD3R_B3 },
      { "P67A-UD4-B3", Model.P67A_UD4_B3 },
      { "P8Z68-V PRO", Model.P8Z68_V_PRO },
      { "X38-DS5", Model.X38_DS5 },
      { "X58A-UD3R", Model.X58A_UD3R },
      { "Z270 PC MATE", Model.Z270_PC_MATE },
      { "Z270 PC MATE (MS-7A72)", Model.Z270_PC_MATE },
      { "Z77 MPower", Model.Z77_MS7751 },
      { "Z77 MPower (MS-7751)", Model.Z77_MS7751 },
      { "Z77A-GD65", Model.Z77_MS7751 },
      { "Z77A-GD65 (MS-7751)", Model.Z77_MS7751 },
      { "Z77A-GD65 GAMING", Model.Z77_MS7751 },
      { "Z77A-GD65 GAMING (MS-7751)", Model.Z77_MS7751 },
      { "Z77A-GD55", Model.Z77_MS7751 },
      { "Z77A-GD55 (MS-7751)", Model.Z77_MS7751 },
      { "Z77A-GD80", Model.Z77_MS7751 },
      { "Z77A-GD80 (MS-7757)", Model.Z77_MS7751 },
      { "Z68A-GD80", Model.Z68_MS7672 },
      { "Z68A-GD80 (MS-7672)", Model.Z68_MS7672 },
      { "P67A-GD80", Model.Z68_MS7672 },
      { "P67A-GD80 (MS-7672)", Model.Z68_MS7672 },
      { "X79-UD3", Model.X79_UD3 },
      { "Z68A-D3H-B3", Model.Z68A_D3H_B3 },
      { "Z68AP-D3", Model.Z68AP_D3 },
      { "Z68X-UD3H-B3", Model.Z68X_UD3H_B3 },
      { "Z68X-UD7-B3", Model.Z68X_UD7_B3 },
      { "Z68XP-UD3R", Model.Z68XP_UD3R },
      { "Z170N-WIFI-CF", Model.Z170N_WIFI },
      { "Z390 M GAMING-CF", Model.Z390_M_GAMING },
      { "Z390 AORUS ULTRA", Model.Z390_AORUS_ULTRA },
      { "Z390 AORUS PRO-CF", Model.Z390_AORUS_PRO },
      { "Z390 UD", Model.Z390_UD },
      { "Z690 AORUS PRO", Model.Z690_AORUS_PRO },
      { "Z690 AORUS ULTRA", Model.Z690_AORUS_ULTRA },
      { "Z690 AORUS MASTER", Model.Z690_AORUS_MASTER },
      { "Z690 GAMING X DDR4", Model.Z690_GAMING_X_DDR4 },
      { "Z790 AORUS PRO X", Model.Z790_AORUS_PRO_X },
      { "Z790 AORUS PRO X WIFI7", Model.Z790_AORUS_PRO_X },
      { "Z790 UD", Model.Z790_UD },
      { "Z790 UD AC", Model.Z790_UD_AC },
      { "Z790 GAMING X", Model.Z790_GAMING_X },
      { "Z790 GAMING X AX", Model.Z790_GAMING_X_AX },
      { "FH67", Model.FH67 },
      { "AX370-Gaming K7", Model.AX370_Gaming_K7 },
      { "PRIME X370-PRO", Model.PRIME_X370_PRO },
      { "PRIME X470-PRO", Model.PRIME_X470_PRO },
      { "PRIME X570-PRO", Model.PRIME_X570_PRO },
      { "ProArt X570-CREATOR WIFI", Model.PROART_X570_CREATOR_WIFI },
      { "Pro WS X570-ACE", Model.PRO_WS_X570_ACE },
      { "ROG MAXIMUS X APEX", Model.ROG_MAXIMUS_X_APEX },
      { "AB350-Gaming 3-CF", Model.AB350_Gaming_3 },
      { "X399 AORUS Gaming 7", Model.X399_AORUS_Gaming_7 },
      { "ROG ZENITH EXTREME", Model.ROG_ZENITH_EXTREME },
      { "ROG ZENITH II EXTREME", Model.ROG_ZENITH_II_EXTREME },
      { "Z170-A", Model.Z170_A },
      { "Z170 PRO GAMING", Model.Z170_PRO_GAMING },
      { "B150M-C", Model.B150M_C },
      { "B150M-C D3", Model.B150M_C_D3 },
      { "Z77 Pro4-M", Model.Z77Pro4M },
      { "X570 Pro4", Model.X570_Pro4 },
      { "X570 Taichi", Model.X570_Taichi },
      { "X570 Phantom Gaming-ITX/TB3", Model.X570_Phantom_Gaming_ITX },
      { "X570 Phantom Gaming 4", Model.X570_Phantom_Gaming_4 },
      { "AX370-Gaming 5", Model.AX370_Gaming_5 },
      { "TUF X470-PLUS GAMING", Model.TUF_X470_PLUS_GAMING },
      { "TUF GAMING X870-PLUS WIFI", Model.TUF_GAMING_X870_PLUS_WIFI },
      { "B360M PRO-VDH (MS-7B24)", Model.B360M_PRO_VDH },
      { "A320M-S2H-CF", Model.A320M_S2H_CF },
      { "B360M H", Model.B360M_H },
      { "B550-A PRO (MS-7C56)", Model.B550A_PRO },
      { "PRO B550-VC (MS-7C56)", Model.B550A_PRO },
      { "MPG B550 GAMING PLUS (MS-7C56)", Model.B550A_PRO },
      { "B450-A PRO (MS-7B86)", Model.B450A_PRO },
      { "B350 GAMING PLUS (MS-7A34)", Model.B350_Gaming_Plus },
      { "B450 AORUS PRO", Model.B450_AORUS_PRO },
      { "B450 AORUS PRO WIFI", Model.B450_AORUS_PRO },
      { "B450 GAMING X", Model.B450_GAMING_X },
      { "B450 AORUS ELITE", Model.B450_AORUS_ELITE },
      { "B450 AORUS ELITE V2", Model.B450_AORUS_ELITE },
      { "B450M AORUS ELITE", Model.B450M_AORUS_ELITE },
      { "B450M AORUS ELITE-CF", Model.B450M_AORUS_ELITE },
      { "B450M GAMING", Model.B450M_GAMING },
      { "B450M GAMING-CF", Model.B450M_GAMING },
      { "B450M AORUS M", Model.B450_AORUS_M },
      { "B450M AORUS M-CF", Model.B450_AORUS_M },
      { "B450M DS3H", Model.B450M_DS3H },
      { "B450M DS3H WIFI", Model.B450M_DS3H },
      { "B450M DS3H-CF", Model.B450M_DS3H },
      { "B450M DS3H WIFI-CF", Model.B450M_DS3H },
      { "B450M DS3H V2", Model.B450M_DS3H },
      { "B450M DS3H V2-CF", Model.B450M_DS3H },
      { "B450M S2H", Model.B450M_S2H },
      { "B450M S2H V2", Model.B450M_S2H },
      { "B450M S2H-CF", Model.B450M_S2H },
      { "B450M S2H V2-CF", Model.B450M_S2H },
      { "B450M H", Model.B450M_H },
      { "B450M H-CF", Model.B450M_H },
      { "B450M K", Model.B450M_K },
      { "B450M K-CF", Model.B450M_K },
      { "B450M I AORUS PRO WIFI", Model.B450_I_AORUS_PRO_WIFI },
      { "B450M I AORUS PRO WIFI-CF", Model.B450_I_AORUS_PRO_WIFI },
      { "X470 AORUS GAMING 7 WIFI-CF", Model.X470_AORUS_GAMING_7_WIFI },
      { "X570 AORUS MASTER", Model.X570_AORUS_MASTER },
      { "X570 AORUS PRO", Model.X570_AORUS_PRO },
      { "X570 AORUS ULTRA", Model.X570_AORUS_ULTRA },
      { "X570 GAMING X", Model.X570_GAMING_X },
      { "TUF GAMING X570-PLUS (WI-FI)", Model.TUF_GAMING_X570_PLUS_WIFI },
      { "TUF GAMING B550M-PLUS (WI-FI)", Model.TUF_GAMING_B550M_PLUS_WIFI },
      { "TUF GAMING B760M-PLUS WIFI D4", Model.TUF_GAMING_B760M_PLUS_WIFI_D4 },
      { "B360 AORUS GAMING 3 WIFI-CF", Model.B360_AORUS_GAMING_3_WIFI_CF },
      { "B550I AORUS PRO AX", Model.B550I_AORUS_PRO_AX },
      { "B550M AORUS PRO", Model.B550M_AORUS_PRO },
      { "B550M AORUS PRO-P", Model.B550M_AORUS_PRO },
      { "B550M AORUS PRO AX", Model.B550M_AORUS_PRO_AX },
      { "B550M AORUS ELITE", Model.B550M_AORUS_ELITE },
      { "B550M GAMING", Model.B550M_GAMING },
      { "B550M DS3H", Model.B550M_DS3H },
      { "B550M DS3H AC", Model.B550M_DS3H_AC },
      { "B550M S2H", Model.B550M_S2H },
      { "B550M H", Model.B550M_H },
      { "B550 AORUS MASTER", Model.B550_AORUS_MASTER },
      { "B550 AORUS PRO", Model.B550_AORUS_PRO },
      { "B550 AORUS PRO V2", Model.B550_AORUS_PRO },
      { "B550 AORUS PRO AC", Model.B550_AORUS_PRO_AC },
      { "B550 AORUS PRO AX", Model.B550_AORUS_PRO_AX },
      { "B550 VISION D", Model.B550_VISION_D },
      { "B550 VISION D-P", Model.B550_VISION_D },
      { "B550 AORUS ELITE", Model.B550_AORUS_ELITE },
      { "B550 AORUS ELITE V2", Model.B550_AORUS_ELITE },
      { "B550 AORUS ELITE AX", Model.B550_AORUS_ELITE_AX },
      { "B550 AORUS ELITE AX V2", Model.B550_AORUS_ELITE_AX },
      { "B550 AORUS ELITE AX V3", Model.B550_AORUS_ELITE_AX },
      { "B550 GAMING X", Model.B550_GAMING_X },
      { "B550 GAMING X V2", Model.B550_GAMING_X },
      { "B550 UD AC", Model.B550_UD_AC },
      { "B550 UD AC-Y1", Model.B550_UD_AC },
      { "B560M AORUS ELITE", Model.B560M_AORUS_ELITE },
      { "B560M AORUS PRO", Model.B560M_AORUS_PRO },
      { "B560M AORUS PRO AX", Model.B560M_AORUS_PRO_AX },
      { "B560I AORUS PRO AX", Model.B560I_AORUS_PRO_AX },
      { "B650 AORUS ELITE", Model.B650_AORUS_ELITE },
      { "B650 EAGLE AX", Model.B650_EAGLE_AX },
      { "B650 AORUS ELITE AX", Model.B650_AORUS_ELITE_AX },
      { "B650 AORUS ELITE V2", Model.B650_AORUS_ELITE_V2 },
      { "B650 AORUS ELITE AX V2", Model.B650_AORUS_ELITE_AX_V2 },
      { "B650 AORUS ELITE AX ICE", Model.B650_AORUS_ELITE_AX_ICE },
      { "B650 GAMING X AX", Model.B650_GAMING_X_AX },
      { "B650E AORUS ELITE AX ICE", Model.B650E_AORUS_ELITE_AX_ICE },
      { "B650M AORUS PRO", Model.B650M_AORUS_PRO },
      { "B650M AORUS PRO AX", Model.B650M_AORUS_PRO_AX },
      { "B650M AORUS ELITE", Model.B650M_AORUS_ELITE },
      { "B650M AORUS ELITE AX", Model.B650M_AORUS_ELITE_AX },
      { "B650I AX", Model.B650I_AX },
      { "A620I AX", Model.B650I_AX },
      { "ROG STRIX Z370-G GAMING", Model.ROG_STRIX_Z370_G_GAMING },
      { "ROG STRIX Z390-E GAMING", Model.ROG_STRIX_Z390_E_GAMING },
      { "ROG STRIX Z390-F GAMING", Model.ROG_STRIX_Z390_F_GAMING },
      { "ROG STRIX Z390-I GAMING", Model.ROG_STRIX_Z390_I_GAMING },
      { "ROG STRIX Z690-A GAMING WIFI D4", Model.ROG_STRIX_Z690_A_GAMING_WIFI_D4 },
      { "ROG STRIX Z690-G GAMING WIFI", Model.ROG_STRIX_Z690_G_GAMING_WIFI },
      { "ROG MAXIMUS XI FORMULA", Model.ROG_MAXIMUS_XI_FORMULA },
      { "ROG MAXIMUS XI HERO", Model.ROG_MAXIMUS_XI_HERO },
      { "ROG MAXIMUS XI HERO (WI-FI)", Model.ROG_MAXIMUS_XI_HERO },
      { "ROG MAXIMUS XII FORMULA", Model.ROG_MAXIMUS_XII_Z490_FORMULA },
      { "ROG MAXIMUS X HERO (WI-FI AC)", Model.ROG_MAXIMUS_X_HERO_WIFI_AC },
      { "ROG MAXIMUS Z690 FORMULA", Model.ROG_MAXIMUS_Z690_FORMULA },
      { "ROG MAXIMUS Z690 HERO", Model.ROG_MAXIMUS_Z690_HERO },
      { "ROG MAXIMUS Z690 EXTREME GLACIAL", Model.ROG_MAXIMUS_Z690_EXTREME_GLACIAL },
      { "ROG STRIX X670E-A GAMING WIFI", Model.ROG_STRIX_X670E_A_GAMING_WIFI },
      { "ROG STRIX X670E-E GAMING WIFI", Model.ROG_STRIX_X670E_E_GAMING_WIFI },
      { "ROG STRIX X670E-F GAMING WIFI", Model.ROG_STRIX_X670E_F_GAMING_WIFI },
      { "ROG STRIX B850-A GAMING WIFI", Model.ROG_STRIX_B850_A_GAMING_WIFI },
      { "ROG STRIX B850-E GAMING WIFI", Model.ROG_STRIX_B850_E_GAMING_WIFI },
      { "ROG STRIX B850-I GAMING WIFI", Model.ROG_STRIX_B850_I_GAMING_WIFI },
      { "ROG STRIX X870E-E GAMING WIFI", Model.ROG_STRIX_X870E_E_GAMING_WIFI },
      { "ROG STRIX X870E-E GAMING WIFI7 R2", Model.ROG_STRIX_X870E_E_GAMING_WIFI },
      { "ROG STRIX X870E-H GAMING WIFI7", Model.ROG_STRIX_X870E_H_GAMING_WIFI7 },
      { "ROG STRIX X870-F GAMING WIFI", Model.ROG_STRIX_X870_F_GAMING_WIFI },
      { "B660GTN", Model.B660GTN },
      { "X670E VALKYRIE", Model.X670E_Valkyrie },
      { "ROG MAXIMUS Z790 HERO", Model.ROG_MAXIMUS_Z790_HERO },
      { "ROG MAXIMUS Z790 DARK HERO", Model.ROG_MAXIMUS_Z790_DARK_HERO },
      { "PRIME Z690-A", Model.PRIME_Z690_A },
      { "Z690 Steel Legend WiFi 6E", Model.Z690_Steel_Legend },
      { "Z690 Steel Legend", Model.Z690_Steel_Legend },
      { "Z690 Extreme WiFi 6E", Model.Z690_Extreme },
      { "Z690 Extreme", Model.Z690_Extreme },
      { "Z790 Pro RS", Model.Z790_Pro_RS },
      { "Z790 Pro RS WiFi", Model.Z790_Pro_RS },
      { "Z790 Taichi", Model.Z790_Taichi },
      { "Z790 Taichi Carrara", Model.Z790_Taichi },
      { "B650M-C", Model.B650M_C },
      { "B650M-CW", Model.B650M_C },
      { "B650M-CX", Model.B650M_C },
      { "B650M-CWX", Model.B650M_C },
      { "B650M GAMING PLUS WIFI (MS-7E24)", Model.B650M_Gaming_Plus_Wifi },
      { "B660 DS3H DDR4-Y1", Model.B660_DS3H_DDR4 },
      { "B660 DS3H DDR4", Model.B660_DS3H_DDR4 },
      { "B660 DS3H AC DDR4-Y1", Model.B660_DS3H_AC_DDR4 },
      { "B660 DS3H AC DDR4", Model.B660_DS3H_AC_DDR4 },
      { "B660M DS3H AX DDR4", Model.B660M_DS3H_AX_DDR4 },
      { "MEG X570 UNIFY", Model.X570_MS7C35 },
      { "MEG X570 UNIFY (MS-7C35)", Model.X570_MS7C35 },
      { "MEG X570 ACE", Model.X570_MS7C35 },
      { "MEG X570 ACE (MS-7C35)", Model.X570_MS7C35 },
      { "ROG STRIX Z790-I GAMING WIFI", Model.ROG_STRIX_Z790_I_GAMING_WIFI },
      { "ROG STRIX Z790-E GAMING WIFI", Model.ROG_STRIX_Z790_E_GAMING_WIFI },
      { "ROG STRIX Z790-E GAMING WIFI II", Model.ROG_STRIX_Z790_E_GAMING_WIFI_II },
      { "ROG STRIX Z890-E GAMING WIFI", Model.ROG_STRIX_Z890_E_GAMING_WIFI },
      { "MPG X570 GAMING PLUS (MS-7C37)", Model.X570_Gaming_Plus },
      { "ROG MAXIMUS Z790 FORMULA", Model.ROG_MAXIMUS_Z790_FORMULA },
      { "Z790 Nova WiFi", Model.Z790_Nova_WiFi },
      { "ROG MAXIMUS XII HERO (WI-FI)", Model.ROG_MAXIMUS_XII_HERO_WIFI },
      { "X670E AORUS XTREME", Model.X670E_AORUS_XTREME },
      { "X870E AORUS PRO", Model.X870E_AORUS_PRO },
      { "X870E AORUS PRO ICE", Model.X870E_AORUS_PRO_ICE },
      { "ROG STRIX X870-I GAMING WIFI", Model.ROG_STRIX_X870_I_GAMING_WIFI },
      { "X870E AORUS XTREME AI TOP", Model.X870E_AORUS_XTREME_AI_TOP },
      { "PROART X870E-CREATOR WIFI", Model.PROART_X870E_CREATOR_WIFI },
      { "PRIME X870-P", Model.PRIME_X870_P },
      { "ROG CROSSHAIR X870E APEX", Model.ROG_CROSSHAIR_X870E_APEX },
      { "ROG CROSSHAIR X870E HERO", Model.ROG_CROSSHAIR_X870E_HERO },
      { "ROG CROSSHAIR X870E DARK HERO", Model.ROG_CROSSHAIR_X870E_DARK_HERO },
      { "MPG Z890 CARBON WIFI (MS-7E17)", Model.Z890_CARBON_WIFI },
      { "MAG X870E TOMAHAWK WIFI (MS-7E59)", Model.X870E_TOMAHAWK_WIFI },
      { "MPG X870E CARBON WIFI (MS-7E49)", Model.X870E_CARBON_WIFI },
      { "MPG Z890 EDGE TI WIFI (MS-7E19)", Model.Z890_EDGE_TI_WIFI },
      { "X11SWN-E", Model.X11SWN_E },
      { "PRO B840-P WIFI (MS-7E57)", Model.B840P_PRO_WIFI },
      { "B840M GAMING PLUS WIFI6E (MS-7E77)", Model.B840M_GAMING_PLUS_WIFI6E },
      { "B850 GAMING PLUS WIFI6E (MS-7E80)", Model.B850_GAMING_PLUS_WIFI6E },
      { "PRO B850-P WIFI (MS-7E56)", Model.B850P_PRO_WIFI },
      { "PRO B850-S WIFI6E (MS-7E80)", Model.B850S_PRO_WIFI6E },
      { "PRO B850M-A WIFI (MS-7E66)", Model.B850MA_PRO_WIFI },
      { "PRO B850M-A WIFI PZ (MS-7E78)", Model.B850MA_PRO_WIFI_PZ },
      { "PRO B850M-P WIFI (MS-7E71)", Model.B850MP_PRO_WIFI },
      { "B850 GAMING PLUS WIFI (MS-7E56)", Model.B850_GAMING_PLUS_WIFI },
      { "B850 GAMING PLUS WIFI PZ (MS-7E75)", Model.B850_GAMING_PLUS_WIFI_PZ },
      { "B850M GAMING PLUS WIFI (MS-7E66)", Model.B850M_GAMING_PLUS_WIFI },
      { "B850M GAMING PLUS WIFI6E (MS-7E81)", Model.B850M_GAMING_PLUS_WIFI6E },
      { "MAG B850M MORTAR (MS-7E61)", Model.B850M_MORTAR },
      { "MAG B850M MORTAR WIFI (MS-7E61)", Model.B850M_MORTAR_WIFI },
      { "MAG B850 TOMAHAWK WIFI (MS-7E53)", Model.B850_TOMAHAWK_WIFI },
      { "MAG B850 TOMAHAWK MAX WIFI (MS-7E62)", Model.B850_TOMAHAWK_MAX_WIFI },
      { "MPG B850 EDGE TI WIFI (MS-7E62)", Model.B850_EDGE_TI_WIFI },
      { "MPG B850I EDGE TI WIFI (MS-7E79)", Model.B850I_EDGE_TI_WIFI },
      { "B850MPOWER (MS-7E83)", Model.B850MPOWER },
      { "X870 GAMING PLUS WIFI (MS-7E47)", Model.X870_GAMING_PLUS_WIFI },
      { "X870E GAMING PLUS WIFI (MS-7E70)", Model.X870E_GAMING_PLUS_WIFI },
      { "MAG X870 TOMAHAWK WIFI (MS-7E51)", Model.X870_TOMAHAWK_WIFI },
      { "MAG X870E TOMAHAWK MAX WIFI PZ (MS-7E84)", Model.X870E_TOMAHAWK_MAX_WIFI_PZ },
      { "MEG X870E GODLIKE (MS-7E48)", Model.X870E_GODLIKE },
      { "MEG X870E GODLIKE X EDITION (MS-7E48)", Model.X870E_GODLIKE },
      { "PRO X870-P WIFI (MS-7E47)", Model.X870P_PRO_WIFI },
      { "PRO X870E-P WIFI (MS-7E70)", Model.X870EP_PRO_WIFI },
      { "MPG X870E EDGE TI WIFI (MS-7E59)", Model.X870E_EDGE_TI_WIFI },
      { "MEG X870E ACE MAX (MS-7E85)", Model.X870E_ACE_MAX },
      { "MEG X870E UNIFY-X MAX (MS-7E73)", Model.X870E_UNIFY_X_MAX },
      { "MEG Z790 GODLIKE MAX (MS-7D85)", Model.Z790_GODLIKE_MAX },
      { "MEG Z890 ACE (MS-7E22)", Model.Z890_ACE },
      { "MEG Z890 UNIFY-X (MS-7E20)", Model.Z890_UNIFY_X },
      { "MAG Z890 TOMAHAWK WIFI (MS-7E32)", Model.Z890_TOMAHAWK_WIFI },
      { "MPG Z890I EDGE TI WIFI (MS-7E33)", Model.Z890I_EDGE_TI_WIFI },
      { "PRO Z890-P WIFI (MS-7E34)", Model.Z890P_PRO_WIFI },
      { "PRO Z890-A WIFI (MS-7E32)", Model.Z890A_PRO_WIFI },
      { "PRO Z890-S WIFI (MS-7E54)", Model.Z890S_PRO_WIFI },
      { "Z890 GAMING PLUS WIFI (MS-7E34)", Model.Z890_GAMING_PLUS_WIFI },
      { "PRO Z890-S WIFI PZ (MS-7E58)", Model.Z890S_PRO_WIFI_PROJECT_ZERO },
      { "B850M Steel Legend WiFi", Model.B850M_STEEL_LEGEND_WIFI },
      { "X870E Taichi", Model.X870E_TAICHI },
      { "X870E Taichi Lite", Model.X870E_TAICHI },
      { "X870E Nova WiFi", Model.X870E_NOVA_WIFI },
      { "B850I Lightning WiFi", Model.B850I_LIGHTNING_WIFI },
      { "X670 AORUS ELITE AX", Model.X670_AORUS_ELITE_AX },
      { "PROART B760-CREATOR D4", Model.PROART_B760_CREATOR_D4 },
      { "TUF GAMING B450-PLUS II", Model.TUF_GAMING_B450_PLUS_II },
      { "FRANBMCP03", Model.FRANBMCP03 },
      { "FRANBMCP06", Model.FRANBMCP06 },
      { "FRANBMCP08", Model.FRANBMCP08 },
      { "FRANBMCP0A", Model.FRANBMCP0A },
      { "FRANBMCP0B", Model.FRANBMCP0B },
      { "FRANBMCP0C", Model.FRANBMCP0C },
      { "FRANGACP04", Model.FRANGACP04 },
      { "FRANGACP06", Model.FRANGACP06 },
      { "FRANGACP08", Model.FRANGACP08 },
      { "FRANMACP04", Model.FRANMACP04 },
      { "FRANMACP06", Model.FRANMACP06 },
      { "FRANMACP08", Model.FRANMACP08 },
      { "FRANMBCP04", Model.FRANMBCP04 },
      { "FRANMCCP04", Model.FRANMCCP04 },
      { "FRANMCCP06", Model.FRANMCCP06 },
      { "FRANMCCP07", Model.FRANMCCP07 },
      { "FRANMDCP05", Model.FRANMDCP05 },
      { "FRANMDCP07", Model.FRANMDCP07 },
      { "FRANMECP02", Model.FRANMECP02 },
      { "FRANMECP05", Model.FRANMECP05 },
      { "FRANMECP06", Model.FRANMECP06 },
      { "FRANMZCP07", Model.FRANMZCP07 },
      { "FRANMZCP09", Model.FRANMZCP09 },
      { "FRANMFCP02", Model.FRANMFCP02 },
      { "FRANMFCP04", Model.FRANMFCP04 },
      { "FRANMFCP06", Model.FRANMFCP06 },
      { "FRAPMACP03", Model.FRAPMACP03 },
      { "FRAPMACP05", Model.FRAPMACP05 },
      { "FRANMGCP05", Model.FRANMGCP05 },
      { "FRANMGCP07", Model.FRANMGCP07 },
      { "FRANMGCP09", Model.FRANMGCP09 },
      { "B760M GAMING PLUS WIFI DDR4", Model.B760M_GAMING_PLUS_WIFI_DDR4 },
    };

    // Product names that carry a suffix (for example a revision).
    private static readonly KeyValuePair<string, Model>[] modelPrefixes = {
      new KeyValuePair<string, Model>("B650M-HDV/M.2", Model.B650M_HDV_M_2),
    };

    public static Model GetModel(string name) {
      if (string.IsNullOrWhiteSpace(name))
        return Model.Unknown;

      // SMBIOS strings are sometimes padded with trailing spaces.
      name = name.Trim();
      if (models.TryGetValue(name, out Model model))
        return model;

      foreach (KeyValuePair<string, Model> entry in modelPrefixes)
        if (name.StartsWith(entry.Key, StringComparison.OrdinalIgnoreCase))
          return entry.Value;

      return Model.Unknown;
    }
  }
}
