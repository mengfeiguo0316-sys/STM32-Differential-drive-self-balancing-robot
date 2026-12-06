using System.Globalization;
using System.Text;

namespace BalanceCar.PidTuner.Core.Protocol;

public enum TunerCommandKind
{
    Set,
    Get,
    Default,
}

/// <summary>一个 key=value 赋值项。</summary>
public sealed record PidAssignment(string Key, double Value);

/// <summary>
/// 一条待下发的命令。Bytes 就是要写进串口的东西（ASCII + CRLF），
/// 与固件 PID_Tuner.c 的 FeedByte/ProcessLine 语义一一对应。
/// </summary>
public sealed record TunerCommand(
    TunerCommandKind Kind,
    string Text,
    byte[] Bytes,
    IReadOnlyList<PidAssignment> Assignments)
{
    /// <summary>
    /// 构造一条命令。文本上限 95 字符（PID_TUNER_LINE_MAX-1），单行最多 5 个赋值，
    /// 否则固件会丢行或回 err，这里直接抛异常防止上位机发出固件一定拒绝的东西。
    /// </summary>
    private static TunerCommand Create(
        TunerCommandKind kind,
        string text,
        IReadOnlyList<PidAssignment> assignments)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw new ArgumentException("命令文本不能为空。", nameof(text));
        }

        if (text.Length > ProtocolInfo.FirmwareMaxLineLength)
        {
            throw new ArgumentException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "命令行 {0} 字符，超过固件上限 {1}（PID_TUNER_LINE_MAX-1）。",
                    text.Length,
                    ProtocolInfo.FirmwareMaxLineLength),
                nameof(text));
        }

        if (assignments != null && assignments.Count > ProtocolInfo.MaxAssignmentsPerLine)
        {
            throw new ArgumentException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "单行最多 {0} 个赋值（PID_TUNER_MAX_ITEMS）。",
                    ProtocolInfo.MaxAssignmentsPerLine),
                nameof(assignments));
        }

        byte[] bytes = Encoding.ASCII.GetBytes(text + ProtocolInfo.Terminator);
        return new TunerCommand(kind, text, bytes, assignments ?? Array.Empty<PidAssignment>());
    }

    /// <summary>"get" —— 查询全部参数，固件回一行 key=value,...</summary>
    public static TunerCommand Get() => Create(TunerCommandKind.Get, "get", Array.Empty<PidAssignment>());

    /// <summary>"default" —— 调用 Balance_PID_Init() 恢复编译期默认值，固件回 "ok"。</summary>
    public static TunerCommand Default() => Create(TunerCommandKind.Default, "default", Array.Empty<PidAssignment>());

    public static TunerCommand Set(PidAssignment assignment) => Set(new[] { assignment });

    /// <summary>
    /// 组一条 "k=v,k=v" 赋值行。固件先整行校验再统一写入（PID_Tuner.c:275-283），
    /// 所以多参数下发是原子的；界面默认仍是一行一个参数，便于逐参数确认。
    /// </summary>
    public static TunerCommand Set(IEnumerable<PidAssignment> assignments)
    {
        if (assignments == null)
        {
            throw new ArgumentNullException(nameof(assignments));
        }

        List<PidAssignment> list = assignments.ToList();
        if (list.Count == 0)
        {
            throw new ArgumentException("至少需要 1 个赋值项。", nameof(assignments));
        }

        var parts = new List<string>(list.Count);
        foreach (PidAssignment assignment in list)
        {
            PidParameterDefinition definition = PidParameterCatalog.Find(assignment.Key);
            if (definition == null)
            {
                throw new ArgumentException("固件不认识的参数名：" + assignment.Key, nameof(assignments));
            }

            if (!PidValueValidator.TryValidate(definition, assignment.Value, out string error))
            {
                throw new ArgumentException(assignment.Key + "=" + assignment.Value + "：" + error, nameof(assignments));
            }

            parts.Add(definition.Key + "=" + PidValueFormatter.Format(definition, assignment.Value));
        }

        return Create(TunerCommandKind.Set, string.Join(",", parts), list);
    }
}
