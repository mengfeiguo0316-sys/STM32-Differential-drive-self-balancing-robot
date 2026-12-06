using System.Text;

namespace BalanceCar.PidTuner.Core.Protocol;

/// <summary>
/// 把收到的字节流切成"行"：
///  - 以 '\r' 或 '\n' 断行（CRLF 时前半段成行，'\n' 只产生一个空行，被忽略）；
///  - 制表符当空格；
///  - 0x20~0x7E 之外的字节直接丢弃（与固件一致）；
///  - 超过 maxLineLength 的行丢弃并计数。
/// 注意：固件的 95 字符上限只约束"发给它"的命令行；它回的 get 有 13 个字段（约 160 字符），
/// 所以接收方向默认放宽到 1024，绝不能沿用 95。
/// 串口/BLE 一次 Read 拿到的可能只有半行，也可能是好几行粘在一起，全部由本类消化。
/// </summary>
public sealed class LineFramer
{
    /// <summary>接收方向允许的最大行长（远大于固件命令行的 95）。</summary>
    public const int DefaultMaxLineLength = 1024;

    private readonly StringBuilder _buffer = new();
    private readonly int _maxLineLength;
    private bool _overflowed;

    public LineFramer(int maxLineLength = DefaultMaxLineLength)
    {
        _maxLineLength = Math.Max(16, maxLineLength);
    }

    /// <summary>被丢弃的非 ASCII/控制字节数（诊断用）。</summary>
    public long DroppedByteCount { get; private set; }

    /// <summary>因超长被丢弃的行数（诊断用）。</summary>
    public int TruncatedLineCount { get; private set; }

    /// <summary>当前已缓存、尚未遇到行尾的字符数。</summary>
    public int PendingLength => _buffer.Length;

    public void Reset()
    {
        _buffer.Clear();
        _overflowed = false;
    }

    /// <summary>喂入一段字节，返回本次凑齐的完整行（不含行尾）。</summary>
    public IReadOnlyList<string> Append(ReadOnlySpan<byte> data)
    {
        var lines = new List<string>(4);

        foreach (byte raw in data)
        {
            byte value = raw;

            if (value == (byte)'\r' || value == (byte)'\n')
            {
                if (_overflowed)
                {
                    _overflowed = false;
                    _buffer.Clear();
                    continue;
                }

                if (_buffer.Length > 0)
                {
                    lines.Add(_buffer.ToString());
                    _buffer.Clear();
                }

                continue;
            }

            if (value == (byte)'\t')
            {
                value = (byte)' ';
            }
            else if (value < 0x20 || value > 0x7E)
            {
                DroppedByteCount++;
                continue;
            }

            if (_overflowed)
            {
                continue;
            }

            if (_buffer.Length >= _maxLineLength)
            {
                _overflowed = true;
                _buffer.Clear();
                TruncatedLineCount++;
                continue;
            }

            _buffer.Append((char)value);
        }

        return lines;
    }
}
