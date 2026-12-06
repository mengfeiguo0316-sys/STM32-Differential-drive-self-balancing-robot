using System.IO.Ports;

namespace BalanceCar.PidTuner.Transport;

/// <summary>
/// 串口参数。默认值来自 Balance_car/Core/Src/usart.c（USART1，115200-8-N-1），
/// 不是猜的；JDY33 透传模块自己的 UART 波特率必须与这里一致，否则收不到任何正确字节。
/// </summary>
public sealed class SerialSettings
{
    public string PortName { get; set; } = string.Empty;

    public int BaudRate { get; set; } = 115200;

    public int DataBits { get; set; } = 8;

    public Parity Parity { get; set; } = Parity.None;

    public StopBits StopBits { get; set; } = StopBits.One;

    public Handshake Handshake { get; set; } = Handshake.None;

    public SerialSettings Clone() => new()
    {
        PortName = PortName,
        BaudRate = BaudRate,
        DataBits = DataBits,
        Parity = Parity,
        StopBits = StopBits,
        Handshake = Handshake,
    };

    public override string ToString() =>
        PortName + " " + BaudRate + "-" + DataBits + ParityShortName(Parity) + StopBitsShortName(StopBits);

    public static string ParityShortName(Parity parity) => parity switch
    {
        Parity.None => "N",
        Parity.Odd => "O",
        Parity.Even => "E",
        Parity.Mark => "M",
        Parity.Space => "S",
        _ => "?",
    };

    public static string StopBitsShortName(StopBits stopBits) => stopBits switch
    {
        StopBits.One => "1",
        StopBits.OnePointFive => "1.5",
        StopBits.Two => "2",
        _ => "?",
    };
}
