using System.Globalization;

namespace BalanceCar.PidTuner.Core.Protocol;

public enum ResponseKind
{
    /// <summary>固件的 "ok"（set/default 成功）。</summary>
    AckOk,

    /// <summary>固件的 "err"（set/default 失败）。</summary>
    AckErr,

    /// <summary>固件对 "get" 的完整回读行。</summary>
    ParameterReport,

    /// <summary>VOFA+ FireWater 遥测行（pitch,pitch_g）。</summary>
    Telemetry,

    /// <summary>无法识别（噪声、被截断的行、其它固件输出）。</summary>
    Unknown,
}

/// <summary>一行被分类后的结果。</summary>
public sealed class ParsedLine
{
    private ParsedLine(
        string raw,
        ResponseKind kind,
        PidParameterSet parameters,
        TelemetrySample? telemetry,
        string note)
    {
        Raw = raw ?? string.Empty;
        Kind = kind;
        Parameters = parameters;
        Telemetry = telemetry;
        Note = note ?? string.Empty;
    }

    public string Raw { get; }

    public ResponseKind Kind { get; }

    public PidParameterSet Parameters { get; }

    public TelemetrySample? Telemetry { get; }

    public string Note { get; }

    public bool IsAck => Kind is ResponseKind.AckOk or ResponseKind.AckErr;

    public bool IsFirmwareReply => IsAck || Kind == ResponseKind.ParameterReport;

    internal static ParsedLine Ack(string raw, bool ok) =>
        new(raw, ok ? ResponseKind.AckOk : ResponseKind.AckErr, null, null,
            ok ? "固件应答 ok" : "固件应答 err（整行被拒绝，参数未写入）");

    internal static ParsedLine Report(string raw, PidParameterSet parameters) =>
        new(raw, ResponseKind.ParameterReport, parameters, null,
            "固件回读：8/8 参数");

    internal static ParsedLine TelemetryLine(string raw, TelemetrySample sample) =>
        new(raw, ResponseKind.Telemetry, null, sample,
            "VOFA+ 遥测：pitch(°), pitch_g(°/s)");

    internal static ParsedLine Unknown(string raw, string note) =>
        new(raw, ResponseKind.Unknown, null, null, note);
}

/// <summary>
/// 行分类与解析。只认主工程 PID_Tuner.c / VOFA+.c 里真实存在的两种下行文本：
///  - "ok" / "err"
///  - "u_kp=...，u_kd=...，...，pwm_max=..."（8 个键，逗号分隔，%.3f / %d）
///  - "1.4,0.0"（两个数，遥测）
/// 任何不符合的行都归为 Unknown，只记日志，不改变界面状态。
/// </summary>
public static class TunerLineParser
{
    public static ParsedLine Parse(string raw)
    {
        string line = (raw ?? string.Empty).Trim(' ', '\t');
        if (line.Length == 0)
        {
            return ParsedLine.Unknown(raw, "空行");
        }

        if (string.Equals(line, "ok", StringComparison.Ordinal))
        {
            return ParsedLine.Ack(raw, true);
        }

        if (string.Equals(line, "err", StringComparison.Ordinal))
        {
            return ParsedLine.Ack(raw, false);
        }

        if (line.IndexOf('=') >= 0)
        {
            return ParseReport(raw, line);
        }

        if (line.IndexOf(',') >= 0)
        {
            return ParseTelemetry(raw, line);
        }

        return ParsedLine.Unknown(raw, "既不是应答也不是回读/遥测");
    }

    private static ParsedLine ParseReport(string raw, string line)
    {
        string[] items = line.Split(',');
        var values = new Dictionary<string, double>(StringComparer.Ordinal);

        foreach (string item in items)
        {
            int separator = item.IndexOf('=');
            if (separator <= 0 || separator == item.Length - 1)
            {
                return ParsedLine.Unknown(raw, "疑似参数回读，但存在缺少 key 或 value 的字段");
            }

            string key = item[..separator].Trim();
            string valueText = item[(separator + 1)..].Trim();

            PidParameterDefinition definition = PidParameterCatalog.Find(key);
            if (definition == null)
            {
                return ParsedLine.Unknown(raw, "疑似参数回读，但寄存器名未知：" + key);
            }

            if (!TryParseNumber(valueText, out double value))
            {
                return ParsedLine.Unknown(raw, "疑似参数回读，但数值无法解析：" + valueText);
            }

            if (values.ContainsKey(key))
            {
                return ParsedLine.Unknown(raw, "疑似参数回读，但键重复：" + key);
            }

            values[key] = value;
        }

        int expected = PidParameterCatalog.All.Count;
        if (values.Count != expected)
        {
            return ParsedLine.Unknown(
                raw,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "疑似参数回读，但只有 {0}/{1} 个参数（可能被截断）",
                    values.Count,
                    expected));
        }

        return ParsedLine.Report(raw, new PidParameterSet(values));
    }

    private static ParsedLine ParseTelemetry(string raw, string line)
    {
        string[] items = line.Split(',');
        if (items.Length != 2)
        {
            return ParsedLine.Unknown(
                raw,
                string.Format(CultureInfo.InvariantCulture, "含逗号但不是 2 字段（{0} 字段）", items.Length));
        }

        if (!TryParseNumber(items[0], out double pitch) ||
            !TryParseNumber(items[1], out double pitchRate))
        {
            return ParsedLine.Unknown(raw, "疑似遥测，但数值无法解析");
        }

        return ParsedLine.TelemetryLine(raw, new TelemetrySample(pitch, pitchRate));
    }

    /// <summary>
    /// 固件 printf 输出固定用 '.' 作小数点（C locale），所以这里必须用 InvariantCulture；
    /// 若用当前区域（例如 de-DE），"1.5" 会被解析成 15。
    /// </summary>
    public static bool TryParseNumber(string text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (!double.TryParse(
                text.Trim(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double parsed))
        {
            return false;
        }

        if (double.IsNaN(parsed) || double.IsInfinity(parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }
}
