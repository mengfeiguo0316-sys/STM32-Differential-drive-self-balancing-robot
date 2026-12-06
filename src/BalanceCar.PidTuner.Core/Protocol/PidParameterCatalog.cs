using System.Globalization;

namespace BalanceCar.PidTuner.Core.Protocol;

/// <summary>
/// 一个可由 PID_Tuner 协议读写的参数定义。
/// 取值范围、名字、分组全部按最新固件协议表（13 个参数）。
/// </summary>
public sealed record PidParameterDefinition(
    string Key,
    string DisplayName,
    string GroupId,
    string Unit,
    double Min,
    double Max,
    bool IntegerOnly,
    int Decimals,
    string Evidence)
{
    /// <summary>分组内显示的短名（组标题已经说明是哪个环）。</summary>
    public string ShortName => Key switch
    {
        "u_kp" or "v_kp" or "t_kp" => "Kp",
        "u_kd" or "t_kd" => "Kd",
        "v_ki" => "Ki",
        "v_s_kp" => "串级 Kp",
        "v_s_ki" => "串级 Ki",
        "zero" => "机械中值",
        "v_speed" => "目标速度",
        "t_turn" => "转向油门",
        "t_yaw" => "目标航向",
        "bt" => "转向模式",
        _ => DisplayName,
    };
}

/// <summary>界面上的参数分组（三个环）。</summary>
public sealed record PidGroup(string Id, string Title);

public static class PidParameterCatalog
{
    public const string GroupUpright = "upright";
    public const string GroupVelocity = "velocity";
    public const string GroupTurn = "turn";

    /// <summary>
    /// 顺序必须与固件 get 回复一致：
    /// u_kp,u_kd,zero,v_kp,v_ki,v_s_kp,v_s_ki,v_speed,t_kp,t_kd,t_turn,t_yaw,bt
    /// </summary>
    public static readonly IReadOnlyList<PidParameterDefinition> All = new[]
    {
        new PidParameterDefinition("u_kp", "直立环 Kp", GroupUpright, null, -10000, 10000, false, 3,
            "协议表：u_kp 直立环 P，-10000~10000"),
        new PidParameterDefinition("u_kd", "直立环 Kd", GroupUpright, null, -10000, 10000, false, 3,
            "协议表：u_kd 直立环 D，-10000~10000"),
        new PidParameterDefinition("zero", "机械中值", GroupUpright, "°", -90, 90, false, 3,
            "协议表：zero 机械中值(°)，-90~90"),

        new PidParameterDefinition("v_kp", "速度环 Kp", GroupVelocity, null, -10000, 10000, false, 3,
            "协议表：v_kp 速度环 P（并联模式用），-10000~10000"),
        new PidParameterDefinition("v_ki", "速度环 Ki", GroupVelocity, null, -10000, 10000, false, 3,
            "协议表：v_ki 速度环 I（并联模式用），-10000~10000"),
        new PidParameterDefinition("v_s_kp", "串级速度环 Kp", GroupVelocity, null, -10, 10, false, 3,
            "协议表：v_s_kp 串级速度环 P（串级模式用），-10~10"),
        new PidParameterDefinition("v_s_ki", "串级速度环 Ki", GroupVelocity, null, -10, 10, false, 3,
            "协议表：v_s_ki 串级速度环 I（串级模式用），-10~10"),
        new PidParameterDefinition("v_speed", "目标速度", GroupVelocity, "mm/s", -1000, 1000, false, 3,
            "协议表：v_speed 目标速度(mm/s)，-1000~1000"),

        new PidParameterDefinition("t_kp", "转向环 Kp", GroupTurn, null, -10000, 10000, false, 3,
            "协议表：t_kp 转向环 P，-10000~10000"),
        new PidParameterDefinition("t_kd", "转向环 Kd", GroupTurn, null, -10000, 10000, false, 3,
            "协议表：t_kd 转向环 D，-10000~10000"),
        new PidParameterDefinition("t_turn", "转向油门", GroupTurn, null, -180, 180, false, 3,
            "协议表：t_turn 转向油门（bt=1 时生效），-180~180"),
        new PidParameterDefinition("t_yaw", "目标航向角", GroupTurn, "°", -360, 360, false, 3,
            "协议表：t_yaw 目标航向角（bt=0 时生效），-360~360"),
        new PidParameterDefinition("bt", "转向模式 bt", GroupTurn, null, 0, 1, true, 0,
            "协议表：bt 仅 0 或 1；0=定点旋转（t_yaw 生效），1=蓝牙转向（t_turn 生效）"),
    };

    public static readonly IReadOnlyList<PidGroup> Groups = new[]
    {
        new PidGroup(GroupUpright, "直立环"),
        new PidGroup(GroupVelocity, "速度环"),
        new PidGroup(GroupTurn, "转向环"),
    };

    private static readonly Dictionary<string, PidParameterDefinition> ByKey =
        All.ToDictionary(p => p.Key, StringComparer.Ordinal);

    public static PidParameterDefinition Find(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        return ByKey.TryGetValue(key, out PidParameterDefinition definition) ? definition : null;
    }

    public static bool IsKnownKey(string key) => Find(key) != null;
}

/// <summary>
/// 参数值校验与格式化。范围照抄协议表；整数参数（bt）只接受整数。
/// </summary>
public static class PidValueValidator
{
    public static bool TryValidate(PidParameterDefinition definition, double value, out string error)
    {
        if (definition == null)
        {
            error = "未知参数。";
            return false;
        }

        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            error = "数值非法。";
            return false;
        }

        if (value < definition.Min || value > definition.Max)
        {
            error = string.Format(
                CultureInfo.InvariantCulture,
                "范围 {0:0.###} ~ {1:0.###}",
                definition.Min,
                definition.Max);
            return false;
        }

        if (definition.IntegerOnly && Math.Abs(value - Math.Round(value, MidpointRounding.AwayFromZero)) > 1e-6)
        {
            error = "必须是整数。";
            return false;
        }

        error = null;
        return true;
    }
}

public static class PidValueFormatter
{
    /// <summary>下发用文本：InvariantCulture，去尾零。</summary>
    public static string Format(PidParameterDefinition definition, double value)
    {
        if (definition.IntegerOnly)
        {
            return ((long)Math.Round(value, MidpointRounding.AwayFromZero))
                .ToString(CultureInfo.InvariantCulture);
        }

        double rounded = Math.Round(value, definition.Decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0)
        {
            rounded = 0;
        }

        return rounded.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>显示用文本（3 位小数）。</summary>
    public static string FormatForDisplay(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "—";
        }

        return value.ToString("0.000", CultureInfo.InvariantCulture);
    }
}
