using System.Globalization;

namespace BalanceCar.PidTuner.Core.Protocol;

/// <summary>
/// 一组 PID 参数值。键永远是固件里的参数名（u_kp/u_kd/...），值是固件里的原始量纲：
/// 协议不做任何缩放，float 文本直传。见 PID_Tuner.c ApplyAssignment()。
/// </summary>
public sealed class PidParameterSet
{
    private readonly Dictionary<string, double> _values;

    public PidParameterSet(IEnumerable<KeyValuePair<string, double>> values)
    {
        _values = new Dictionary<string, double>(StringComparer.Ordinal);
        if (values != null)
        {
            foreach (KeyValuePair<string, double> pair in values)
            {
                _values[pair.Key] = pair.Value;
            }
        }
    }

    public static PidParameterSet Empty { get; } = new PidParameterSet(null);

    public IReadOnlyDictionary<string, double> Values => _values;

    public int Count => _values.Count;

    public bool IsComplete =>
        PidParameterCatalog.All.All(definition => _values.ContainsKey(definition.Key));

    public bool TryGet(string key, out double value) => _values.TryGetValue(key, out value);

    public double? Get(string key) => _values.TryGetValue(key, out double value) ? value : null;

    public PidParameterSet With(string key, double value)
    {
        var copy = new Dictionary<string, double>(_values, StringComparer.Ordinal) { [key] = value };
        return new PidParameterSet(copy);
    }

    /// <summary>按固件 get 回复的字段顺序拼成一行（不含 CRLF），用于日志里做对照。</summary>
    public string ToCanonicalLine()
    {
        var parts = new List<string>(PidParameterCatalog.All.Count);
        foreach (PidParameterDefinition definition in PidParameterCatalog.All)
        {
            if (!_values.TryGetValue(definition.Key, out double value))
            {
                continue;
            }

            string text = definition.IntegerOnly
                ? ((long)Math.Round(value, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)
                : PidValueFormatter.FormatForDisplay(value);
            parts.Add(definition.Key + "=" + text);
        }

        return string.Join(",", parts);
    }
}
