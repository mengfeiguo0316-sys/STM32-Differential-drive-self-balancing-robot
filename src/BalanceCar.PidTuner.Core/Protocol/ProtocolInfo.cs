namespace BalanceCar.PidTuner.Core.Protocol;

/// <summary>协议常量，按最新固件协议表（USART3 + 蓝牙透传）。</summary>
public static class ProtocolInfo
{
    /// <summary>USART3，230400 bps（与模块 UART 保持一致）。</summary>
    public const int DefaultBaudRate = 230400;

    public const int DefaultDataBits = 8;

    public const string DefaultParity = "None";

    public const string DefaultStopBits = "One";

    public const string DefaultHandshake = "None";

    /// <summary>单行最长 95 字符，溢出回 err 并丢弃该行。</summary>
    public const int FirmwareMaxLineLength = 95;

    /// <summary>一行 1~5 个赋值；13 个参数要分 3 行发。</summary>
    public const int MaxAssignmentsPerLine = 5;

    public const int ParameterCount = 13;

    public const string Terminator = "\r\n";

    public const string UartEvidence =
        "协议表：USART3，9600-8-N-1，无硬件流控，经蓝牙透传（纯字节流）。";

    public const string RemovedKeysNote =
        "pwm_max 与 dead 已从固件删除，发送这两个名字会回 err。";
}
