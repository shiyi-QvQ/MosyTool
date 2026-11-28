using System.Collections.Generic;

namespace Mosytool.Services;

/// <summary>
/// hw_code → 芯片型号名。数据来自 mtkclient 的 config/brom_config.py
/// （hwconfig 每项的键/dacode → name），收录范围是内置 DA 实际声明过的芯片号。
///
/// 为什么需要这张表：一份全机型 DA 能列出几十个芯片号，光看「0x6765」没人知道
/// 那是天玑 700 那一代；反过来，用户手里是 MT6757 的机器，也得先知道哪份 DA 认得它。
///
/// 注意 hw_code 不等于型号里的数字：天玑 9400 是 MT6991，但 hw_code 是 0x1357。
/// brom_config 里少数功能机/IoT 条目只留了 hwcode 没有 name，这里不做猜测，
/// 直接回退成十六进制显示。
/// </summary>
public static class MtkChipNames
{
    /// <summary>hw_code → 型号名。「天玑 xx」这类市场名只收录已核实的，
    /// 其余保留 MT 型号（一个型号常覆盖多款衍生芯片，如 MT6765/MT8768t）。</summary>
    private static readonly Dictionary<ushort, string> Names = new()
    {
        [0x0598] = "ELBRUS/MT0598",
        [0x0907] = "MT6983",
        [0x0992] = "MT6880/MT6890 Modem",
        [0x1066] = "MT6781",
        [0x1129] = "MT6855",
        [0x1172] = "天玑 8100/8000/8000-Max",   // MT6895
        [0x1208] = "MT6789/MT8781V",
        [0x1209] = "MT6835",
        [0x1229] = "MT6886",
        [0x1296] = "MT6985",
        [0x1357] = "天玑 9400",                  // MT6991
        [0x1471] = "MT6993",
        [0x2523] = "MT2523",
        [0x2601] = "MT2601",
        [0x2625] = "MT2625",
        [0x3967] = "MT3967",
        [0x5932] = "MT5932",
        [0x6225] = "MT6225",
        [0x6226] = "MT6226",
        [0x6236] = "MT6236",
        [0x6238] = "MT6238",
        [0x6253] = "MT6253",
        [0x6255] = "MT6255",
        [0x6256] = "MT6256",
        [0x625A] = "MT625a",
        [0x6261] = "MT6261/MT2503",
        [0x6268] = "MT6268",
        [0x6270] = "MT6270",
        [0x6276] = "MT6276",
        [0x6280] = "MT6280",
        [0x6291] = "MT6291",
        [0x6570] = "MT6570/MT8321",
        [0x6571] = "MT6571",
        [0x6572] = "MT6572",
        [0x6573] = "MT6573/MT6260",
        [0x6575] = "MT6575/MT8317",
        [0x6577] = "MT6577",
        [0x6580] = "MT6580",
        [0x6582] = "MT6582/MT6574/MT8382",
        [0x6583] = "MT6583/6589",
        [0x6592] = "MT6592/MT8392",
        [0x6595] = "MT6595",
        [0x6735] = "MT6735/T,MT8735A",
        [0x6739] = "MT6739/MT6731/MT8765",
        [0x6752] = "MT6752",
        [0x6755] = "MT6750",
        [0x6757] = "MT6757/MT6757D",
        [0x6758] = "MT6758",
        [0x6761] = "MT6761/6762/3369/8766B/8761/AC8259/AC8257",
        [0x6763] = "MT6763",
        [0x6765] = "MT6765/MT8768t",
        [0x6768] = "MT6768/MT6769",
        [0x6771] = "MT6771/MT8385/MT8183/MT8666",
        [0x6779] = "MT6779",
        [0x6781] = "MT6781",
        [0x6785] = "MT6785",
        [0x6795] = "MT6795",
        [0x6797] = "MT6797/MT6767",
        [0x6799] = "MT6799",
        [0x6833] = "MT6833",
        [0x6853] = "MT6853",
        [0x6873] = "MT6873",
        [0x6877] = "MT6877/MT6877V/MT8791N",
        [0x6885] = "MT6885/6883/6889/6880/6890",
        [0x6893] = "MT6891/MT6893",
        [0x7682] = "MT7682",
        [0x7686] = "MT7686",
        [0x8127] = "MT8127/MT3367/AC8227L",
        [0x8135] = "MT8135",
        [0x8163] = "MT8163",
        [0x8167] = "MT8167/MT8516/MT8362",
        [0x8168] = "MT8168/MT6357",
        [0x8173] = "MT8173",
        [0x8195] = "MT8195 Chromebook",
        [0x8512] = "MT8512",
        [0x8518] = "MT8518 VoiceAssistant",
        [0x8590] = "MT8590/MT7683/MT8521/MT7623",
        [0x8695] = "MT8695",
        [0x8696] = "MT8696",
    };

    /// <summary>型号名；未收录的芯片号显示成十六进制，至少还能和日志里的 hw_code 对上。</summary>
    public static string Name(ushort hwCode)
        => Names.TryGetValue(hwCode, out var name) ? name : $"0x{hwCode:X4}";

    /// <summary>型号名带上芯片号，形如「MT6765/MT8768t（0x6765）」。单芯片 DA 用这个显示。</summary>
    public static string Describe(ushort hwCode)
        => Names.TryGetValue(hwCode, out var name) ? $"{name}（0x{hwCode:X4}）" : $"0x{hwCode:X4}";

    /// <summary>DA 声明的芯片名列表，按 hw_code 去重并保留条目原顺序
    /// （DA 里的条目顺序就是 mtkclient 的排列顺序，从老到新）。</summary>
    public static List<string> OfDa(MtkDaInfo info)
    {
        var seen = new HashSet<ushort>();
        var names = new List<string>();
        foreach (var entry in info.Entries)
        {
            // hw_code 0 是占位条目（MTK_AllInOne_DA_iot 里就带着一条），不是真芯片
            if (entry.HwCode == 0) continue;
            if (!seen.Add(entry.HwCode)) continue;
            names.Add(Name(entry.HwCode));
        }
        return names;
    }
}
