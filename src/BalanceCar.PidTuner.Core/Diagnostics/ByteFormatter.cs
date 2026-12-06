using System.Text;

namespace BalanceCar.PidTuner.Core.Diagnostics;

/// <summary>日志用的字节格式化。文本视图要把 CR/LF/非法字节显式画出来，便于和串口助手逐字节对照。</summary>
public static class ByteFormatter
{
    /// <summary>大写十六进制，空格分隔，例如 "75 5F 6B 70 3D 32 32 30 0D 0A"。</summary>
    public static string ToHex(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(data.Length * 3);
        for (int i = 0; i < data.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append(data[i].ToString("X2"));
        }

        return builder.ToString();
    }

    /// <summary>带偏移和 ASCII 列的十六进制，用于导出日志。</summary>
    public static string ToHexDump(ReadOnlySpan<byte> data, int bytesPerLine = 16)
    {
        if (data.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        for (int offset = 0; offset < data.Length; offset += bytesPerLine)
        {
            int count = Math.Min(bytesPerLine, data.Length - offset);
            builder.Append(offset.ToString("X4")).Append("  ");

            for (int i = 0; i < bytesPerLine; i++)
            {
                builder.Append(i < count ? data[offset + i].ToString("X2") : "  ");
                builder.Append(' ');
            }

            builder.Append(" |");
            for (int i = 0; i < count; i++)
            {
                byte value = data[offset + i];
                builder.Append(value >= 0x20 && value <= 0x7E ? (char)value : '.');
            }

            builder.Append('|');
            if (offset + count < data.Length)
            {
                builder.AppendLine();
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// 文本视图：可打印 ASCII 原样显示，CR/LF 显示成 \r \n，其它字节显示成 \xNN。
    /// 这样 "\r\n" 到底有没有、结尾是不是少了一个字节，一眼就能看出来。
    /// </summary>
    public static string ToEscapedText(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(data.Length + 8);
        foreach (byte value in data)
        {
            switch (value)
            {
                case (byte)'\r':
                    builder.Append("\\r");
                    break;
                case (byte)'\n':
                    builder.Append("\\n");
                    break;
                case (byte)'\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (value >= 0x20 && value <= 0x7E)
                    {
                        builder.Append((char)value);
                    }
                    else
                    {
                        builder.Append("\\x").Append(value.ToString("X2"));
                    }

                    break;
            }
        }

        return builder.ToString();
    }
}
