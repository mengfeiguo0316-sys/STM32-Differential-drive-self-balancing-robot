using System.Drawing;
using System.Windows.Forms;
using BalanceCar.PidTuner.Core.Protocol;

namespace BalanceCar.PidTuner.Ui;

/// <summary>
/// 界面上的一行参数：左边是"待发送值"（编辑框），右边分开显示"最近发送"和"小车回读"。
/// 三个状态互不覆盖，避免把"点过发送"误当成"小车已生效"。
/// </summary>
public sealed class ParameterRow
{
    public ParameterRow(
        PidParameterDefinition definition,
        TextBox editor,
        Button sendButton,
        Label lastSentLabel,
        Label readbackLabel)
    {
        Definition = definition;
        Editor = editor;
        SendButton = sendButton;
        LastSentLabel = lastSentLabel;
        ReadbackLabel = readbackLabel;
    }

    public PidParameterDefinition Definition { get; }

    public TextBox Editor { get; }

    public Button SendButton { get; }

    public Label LastSentLabel { get; }

    public Label ReadbackLabel { get; }

    /// <summary>用户在编辑框里改过、还没成功下发。</summary>
    public bool Dirty { get; set; }

    public double? LastSent { get; set; }

    public bool LastSentConfirmed { get; set; }

    public double? Readback { get; set; }

    public bool TryReadEditorValue(out double value, out string error)
    {
        value = 0;
        string text = Editor.Text.Trim();
        if (text.Length == 0)
        {
            error = "请输入数值。";
            return false;
        }

        if (!double.TryParse(
                text,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out value))
        {
            error = "不是合法数字（必须用 '.' 作小数点，例如 220 或 2.5）。";
            return false;
        }

        return PidValueValidator.TryValidate(Definition, value, out error);
    }

    public void SetReadback(double value)
    {
        Readback = value;
        ReadbackLabel.Text = PidValueFormatter.FormatForDisplay(value);
        ReadbackLabel.ForeColor = SystemColors.ControlText;
    }

    /// <summary>固件回了 err：整行被拒绝，值没有生效，用红色 ✗ 标出来。</summary>
    public void SetLastSentRejected(double value)
    {
        LastSent = value;
        LastSentConfirmed = false;
        LastSentLabel.Text = PidValueFormatter.FormatForDisplay(value) + " ✗";
        LastSentLabel.ForeColor = Color.FromArgb(190, 36, 36);
    }

    public void SetLastSent(double value, bool confirmed)
    {
        LastSent = value;
        LastSentConfirmed = confirmed;
        LastSentLabel.Text = PidValueFormatter.FormatForDisplay(value) + (confirmed ? string.Empty : " ?");
        LastSentLabel.ForeColor = confirmed
            ? Color.FromArgb(22, 140, 60)
            : Color.FromArgb(196, 120, 0);
    }

    public void MarkDirty()
    {
        Dirty = true;
        Editor.BackColor = Color.FromArgb(255, 250, 225);
    }

    public void MarkClean()
    {
        Dirty = false;
        Editor.BackColor = SystemColors.Window;
    }
}
