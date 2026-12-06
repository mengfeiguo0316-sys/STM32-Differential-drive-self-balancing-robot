using System.Drawing.Drawing2D;

namespace BalanceCar.PidTuner.App;

/// <summary>
/// 遥控摇杆：拖动/方向键输出归一化到 [-1,1] 的 (X, Y)，X 右为正、Y 上为正。
/// 松手自动回中（发 0），避免"手一松车还在跑"。
/// </summary>
public sealed class JoystickPad : Control
{
    private const float DeadZone = 0.06f;
    private const float KnobRadius = 16f;

    private PointF _value;
    private bool _dragging;
    private bool _padEnabled = true;

    public JoystickPad()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true);

        TabStop = true;
        Size = new Size(260, 260);
        BackColor = Color.White;
        Cursor = Cursors.Hand;
    }

    /// <summary>归一化值：X 右为正，Y 上为正，范围 [-1,1]。</summary>
    public PointF Value => _value;

    /// <summary>禁用摇杆（断开/未启用遥控时），并清回中位。</summary>
    public bool PadEnabled
    {
        get => _padEnabled;
        set
        {
            if (_padEnabled == value)
            {
                return;
            }

            _padEnabled = value;
            if (!value)
            {
                _dragging = false;
                SetValue(PointF.Empty);
            }

            Invalidate();
        }
    }

    public event EventHandler ValueChanged;

    private float Radius => Math.Max(8f, Math.Min(Width, Height) / 2f - 12f);

    private PointF Center => new(Width / 2f, Height / 2f);

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        PointF center = Center;
        float radius = Radius;

        using (var back = new SolidBrush(Color.FromArgb(247, 249, 252)))
        {
            g.FillEllipse(back, center.X - radius, center.Y - radius, radius * 2, radius * 2);
        }

        using (var border = new Pen(Color.FromArgb(203, 212, 226), 2f))
        {
            g.DrawEllipse(border, center.X - radius, center.Y - radius, radius * 2, radius * 2);
        }

        using (var axis = new Pen(Color.FromArgb(226, 231, 239), 1f))
        {
            g.DrawLine(axis, center.X - radius, center.Y, center.X + radius, center.Y);
            g.DrawLine(axis, center.X, center.Y - radius, center.X, center.Y + radius);
        }

        using (var dead = new Pen(Color.FromArgb(233, 237, 244), 1f))
        {
            float dz = radius * DeadZone;
            g.DrawEllipse(dead, center.X - dz, center.Y - dz, dz * 2, dz * 2);
        }

        float x = center.X + (_value.X * radius);
        float y = center.Y - (_value.Y * radius);

        Color knobColor = !_padEnabled
            ? Color.FromArgb(200, 205, 212)
            : _dragging ? Color.FromArgb(42, 116, 236) : Color.FromArgb(84, 146, 240);

        using (var knob = new SolidBrush(knobColor))
        {
            g.FillEllipse(knob, x - KnobRadius, y - KnobRadius, KnobRadius * 2, KnobRadius * 2);
        }

        using (var ring = new Pen(Color.White, 2f))
        {
            g.DrawEllipse(ring, x - KnobRadius, y - KnobRadius, KnobRadius * 2, KnobRadius * 2);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!_padEnabled || e.Button != MouseButtons.Left)
        {
            return;
        }

        Focus();
        _dragging = true;
        UpdateFromPoint(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            UpdateFromPoint(e.Location);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        SetValue(PointF.Empty);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_dragging && !Capture)
        {
            _dragging = false;
            SetValue(PointF.Empty);
        }
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Space
        || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!_padEnabled)
        {
            return;
        }

        PointF step = new(0.12f, 0.12f);
        PointF next = _value;

        switch (e.KeyCode)
        {
            case Keys.Left:
                next = new PointF(_value.X - step.X, _value.Y);
                break;
            case Keys.Right:
                next = new PointF(_value.X + step.X, _value.Y);
                break;
            case Keys.Up:
                next = new PointF(_value.X, _value.Y + step.Y);
                break;
            case Keys.Down:
                next = new PointF(_value.X, _value.Y - step.Y);
                break;
            case Keys.Space:
                next = PointF.Empty;
                break;
            default:
                return;
        }

        e.Handled = true;
        SetValue(Clamp(next));
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down)
        {
            e.Handled = true;
            SetValue(PointF.Empty);
        }
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        SetValue(PointF.Empty);
    }

    private void UpdateFromPoint(Point location)
    {
        PointF center = Center;
        float radius = Radius;

        PointF value = new(
            (location.X - center.X) / radius,
            (center.Y - location.Y) / radius);

        value = Clamp(value);

        // 只有超出死区才生效，避免手抖/回中时来回发。
        if (Math.Abs(value.X) < DeadZone && Math.Abs(value.Y) < DeadZone)
        {
            value = PointF.Empty;
        }

        SetValue(value);
    }

    private static PointF Clamp(PointF value)
    {
        float x = Math.Clamp(value.X, -1f, 1f);
        float y = Math.Clamp(value.Y, -1f, 1f);

        // 圆盘限制：斜向不能超过半径。
        float length = MathF.Sqrt((x * x) + (y * y));
        if (length > 1f)
        {
            x /= length;
            y /= length;
        }

        return new PointF(x, y);
    }

    private void SetValue(PointF value)
    {
        if (Math.Abs(_value.X - value.X) < 0.001f && Math.Abs(_value.Y - value.Y) < 0.001f)
        {
            Invalidate();
            return;
        }

        _value = value;
        Invalidate();
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }
}
