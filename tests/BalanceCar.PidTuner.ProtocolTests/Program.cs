using System.Globalization;
using System.Text;
using BalanceCar.PidTuner.Core.Diagnostics;
using BalanceCar.PidTuner.Core.Protocol;
using BalanceCar.PidTuner.Core.Session;

namespace BalanceCar.PidTuner.ProtocolTests;

/// <summary>
/// 不带测试框架的断言测试（避免额外 NuGet 依赖）。退出码 0 = 全过，1 = 有失败。
/// 规格来源：最新固件协议表（USART3 + 蓝牙，13 个参数）。
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;

    // 固件 get 的回复（与协议表一字不差）
    private const string FirmwareGetReply =
        "u_kp=300.000,u_kd=15.000,zero=1.380,v_kp=6.000,v_ki=2.000,v_s_kp=0.023," +
        "v_s_ki=0.010,v_speed=0.000,t_kp=20.000,t_kd=12.000,t_turn=0.000,t_yaw=0.000,bt=0";

    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        Run("命令编码：u_kp=320 -> ASCII + CRLF", () =>
        {
            TunerCommand command = TunerCommand.Set(new PidAssignment("u_kp", 320));
            Equal("u_kp=320", command.Text);
            Equal("75 5F 6B 70 3D 33 32 30 0D 0A", ByteFormatter.ToHex(command.Bytes));
            Equal(10, command.Bytes.Length);
        });

        Run("命令编码：一行两个赋值（串级参数）", () =>
        {
            TunerCommand command = TunerCommand.Set(new[]
            {
                new PidAssignment("v_s_kp", 0.025),
                new PidAssignment("v_s_ki", 0.012),
            });
            Equal("v_s_kp=0.025,v_s_ki=0.012", command.Text);
            True(command.Bytes[^2] == 0x0D && command.Bytes[^1] == 0x0A, "结尾必须是 CRLF");
        });

        Run("命令编码：get / default 的字节", () =>
        {
            Equal("67 65 74 0D 0A", ByteFormatter.ToHex(TunerCommand.Get().Bytes));
            Equal("64 65 66 61 75 6C 74 0D 0A", ByteFormatter.ToHex(TunerCommand.Default().Bytes));
        });

        Run("校验：每类边界（含已删除的 pwm_max）", () =>
        {
            // 串级速度环范围 -10~10
            Equal("v_s_kp=10", TunerCommand.Set(new PidAssignment("v_s_kp", 10)).Text);
            Throws<ArgumentException>(() => TunerCommand.Set(new PidAssignment("v_s_kp", 10.5)));

            // 目标速度 -1000~1000
            Equal("v_speed=-1000", TunerCommand.Set(new PidAssignment("v_speed", -1000)).Text);
            Throws<ArgumentException>(() => TunerCommand.Set(new PidAssignment("v_speed", 1001)));

            // 转向油门 -180~180 / 航向 -360~360
            Equal("t_turn=180", TunerCommand.Set(new PidAssignment("t_turn", 180)).Text);
            Throws<ArgumentException>(() => TunerCommand.Set(new PidAssignment("t_turn", 181)));
            Throws<ArgumentException>(() => TunerCommand.Set(new PidAssignment("t_yaw", 361)));

            // 机械中值 -90~90
            Equal("zero=-90", TunerCommand.Set(new PidAssignment("zero", -90)).Text);
            Throws<ArgumentException>(() => TunerCommand.Set(new PidAssignment("zero", -91)));

            // bt 只能是整数 0/1
            Equal("bt=1", TunerCommand.Set(new PidAssignment("bt", 1)).Text);
            Throws<ArgumentException>(() => TunerCommand.Set(new PidAssignment("bt", 2)));
            Throws<ArgumentException>(() => TunerCommand.Set(new PidAssignment("bt", 0.5)));

            // 已删除的参数名必须被拦住，不能发出去
            Throws<ArgumentException>(() => TunerCommand.Set(new PidAssignment("pwm_max", 3599)));
            Throws<ArgumentException>(() => TunerCommand.Set(new PidAssignment("dead", 1)));

            // 单行最多 5 个赋值
            Throws<ArgumentException>(() => TunerCommand.Set(new[]
            {
                new PidAssignment("u_kp", 1),
                new PidAssignment("u_kd", 1),
                new PidAssignment("zero", 1),
                new PidAssignment("v_kp", 1),
                new PidAssignment("v_ki", 1),
                new PidAssignment("t_kp", 1),
            }));
        });

        Run("解析：固件 get 的 13 字段回读", () =>
        {
            ParsedLine parsed = TunerLineParser.Parse(FirmwareGetReply);
            Equal(ResponseKind.ParameterReport, parsed.Kind);
            Equal(13, parsed.Parameters.Count);
            True(parsed.Parameters.IsComplete, "13 个参数都应该被解析出来");
            Near(300.0, parsed.Parameters.Get("u_kp").Value, 1e-9);
            Near(0.023, parsed.Parameters.Get("v_s_kp").Value, 1e-9);
            Near(12.0, parsed.Parameters.Get("t_kd").Value, 1e-9);
            Near(0.0, parsed.Parameters.Get("bt").Value, 1e-9);
        });

        Run("解析：13 字段回读的顺序与协议表一致", () =>
        {
            ParsedLine parsed = TunerLineParser.Parse(FirmwareGetReply);
            Equal(FirmwareGetReply, parsed.Parameters.ToCanonicalLine());
        });

        Run("解析：缺字段 / 已删除参数名都不算完整回读", () =>
        {
            string missingOne = FirmwareGetReply.Replace(",bt=0", string.Empty);
            Equal(ResponseKind.Unknown, TunerLineParser.Parse(missingOne).Kind);
            Equal(ResponseKind.Unknown, TunerLineParser.Parse("u_kp=300.000,pwm_max=3599").Kind);
        });

        Run("解析：遥测行与 ok/err", () =>
        {
            ParsedLine telemetry = TunerLineParser.Parse("1.4,0.0");
            Equal(ResponseKind.Telemetry, telemetry.Kind);
            Near(1.4, telemetry.Telemetry.Value.PitchDeg, 1e-9);

            Equal(ResponseKind.AckOk, TunerLineParser.Parse("ok").Kind);
            Equal(ResponseKind.AckErr, TunerLineParser.Parse("err").Kind);
            Equal(ResponseKind.AckOk, TunerLineParser.Parse("  ok\t").Kind);
        });

        Run("分帧：半帧 + 粘帧 + CRLF 被拆开", () =>
        {
            var framer = new LineFramer();

            Equal(0, framer.Append(Encoding.ASCII.GetBytes("u_kp=3")).Count);
            var second = framer.Append(Encoding.ASCII.GetBytes("00.000\r\n"));
            Equal(1, second.Count);
            Equal("u_kp=300.000", second[0]);

            var both = framer.Append(Encoding.ASCII.GetBytes("ok\r\nerr\r\n"));
            Equal(2, both.Count);
            Equal("ok", both[0]);

            var split = framer.Append(Encoding.ASCII.GetBytes("ok\r"));
            Equal(1, split.Count);
            Equal(0, framer.Append(Encoding.ASCII.GetBytes("\n")).Count);
        });

        Run("分帧：超长行丢弃、非 ASCII 丢弃、制表符当空格", () =>
        {
            var framer = new LineFramer();
            var result = framer.Append(Encoding.ASCII.GetBytes(new string('a', LineFramer.DefaultMaxLineLength + 1) + "\r\nok\r\n"));
            Equal(1, result.Count);
            Equal("ok", result[0]);
            Equal(1, framer.TruncatedLineCount);

            // 13 字段的 get 回复约 160 字符，必须能完整成行（不能沿用固件命令行的 95 限制）
            var reply = new LineFramer();
            var replyLines = reply.Append(Encoding.ASCII.GetBytes(FirmwareGetReply + "\r\n"));
            Equal(1, replyLines.Count);
            Equal(ResponseKind.ParameterReport, TunerLineParser.Parse(replyLines[0]).Kind);

            var noisy = new LineFramer();
            var noisyLines = noisy.Append(new byte[] { 0xFF, 0x80, (byte)'o', (byte)'k', 0x0D });
            Equal(1, noisyLines.Count);
            Equal("ok", noisyLines[0]);
            Equal(2L, noisy.DroppedByteCount);

            var tabbed = new LineFramer();
            Equal(" ok", tabbed.Append(Encoding.ASCII.GetBytes("\tok\r\n"))[0]);
        });

        Run("编码 -> 固件回读 -> 再解析：数值一致", () =>
        {
            var assignments = new[]
            {
                new PidAssignment("u_kp", 305.25),
                new PidAssignment("u_kd", 14.5),
                new PidAssignment("v_s_kp", 0.027),
                new PidAssignment("v_s_ki", 0.011),
                new PidAssignment("bt", 1),
            };

            TunerCommand command = TunerCommand.Set(assignments);
            True(command.Text.Length <= ProtocolInfo.FirmwareMaxLineLength, "命令行不能超过 95 字符");

            var values = new Dictionary<string, double>
            {
                ["zero"] = 1.38,
                ["v_kp"] = 6.0,
                ["v_ki"] = 2.0,
                ["v_speed"] = 0.0,
                ["t_kp"] = 20.0,
                ["t_kd"] = 12.0,
                ["t_turn"] = 0.0,
                ["t_yaw"] = 0.0,
            };
            foreach (PidAssignment assignment in assignments)
            {
                values[assignment.Key] = assignment.Value;
            }

            string reply = string.Join(",", PidParameterCatalog.All.Select(definition =>
                definition.IntegerOnly
                    ? definition.Key + "=" + ((long)Math.Round(values[definition.Key])).ToString(CultureInfo.InvariantCulture)
                    : definition.Key + "=" + values[definition.Key].ToString("F3", CultureInfo.InvariantCulture)));

            ParsedLine parsed = TunerLineParser.Parse(reply);
            Equal(ResponseKind.ParameterReport, parsed.Kind);
            foreach (PidAssignment assignment in assignments)
            {
                Near(assignment.Value, parsed.Parameters.Get(assignment.Key).Value, 5e-4);
            }
        });

        Run("区域设置无关：de-DE 下也必须用 '.' 作小数点", () =>
        {
            CultureInfo original = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                CultureInfo.CurrentUICulture = new CultureInfo("de-DE");

                Equal("v_s_kp=0.025", TunerCommand.Set(new PidAssignment("v_s_kp", 0.025)).Text);
                Near(1.5, TunerLineParser.Parse("1.5,0.0").Telemetry.Value.PitchDeg, 1e-9);
            }
            finally
            {
                CultureInfo.CurrentCulture = original;
                CultureInfo.CurrentUICulture = original;
            }
        });

        Run("会话：set 收到 ok 才算确认", () =>
        {
            var session = new TunerSession();
            var written = new List<byte[]>();
            session.WriteBytes = bytes =>
            {
                written.Add(bytes);
                return true;
            };

            Task feed = Task.Run(async () =>
            {
                await Task.Delay(40);
                session.Feed(Encoding.ASCII.GetBytes("1.5,0.0\r\n"));
                await Task.Delay(20);
                session.Feed(Encoding.ASCII.GetBytes("ok\r\n"));
            });

            CommandResult result = session
                .ExecuteAsync(TunerCommand.Set(new PidAssignment("u_kp", 320)), TimeSpan.FromMilliseconds(500))
                .GetAwaiter().GetResult();

            feed.GetAwaiter().GetResult();
            Equal(CommandOutcome.Ok, result.Outcome);
            Equal(1, written.Count);
            Equal("u_kp=320\r\n", Encoding.ASCII.GetString(written[0]));
        });

        Run("会话：没有应答就是 Timeout，绝不假装成功", () =>
        {
            var session = new TunerSession();
            session.WriteBytes = _ => true;

            CommandResult result = session
                .ExecuteAsync(TunerCommand.Set(new PidAssignment("v_ki", 2)), TimeSpan.FromMilliseconds(120))
                .GetAwaiter().GetResult();

            Equal(CommandOutcome.Timeout, result.Outcome);
            True(result.Message.Contains("未确认"), "超时消息必须说明未确认");

            session.Feed(Encoding.ASCII.GetBytes("ok\r\n"));
            Equal(CommandOutcome.Timeout, result.Outcome);
        });

        Run("会话：get 只有收到完整 13 字段才完成", () =>
        {
            var session = new TunerSession();
            session.WriteBytes = _ => true;

            Task feed = Task.Run(async () =>
            {
                await Task.Delay(40);
                session.Feed(Encoding.ASCII.GetBytes(FirmwareGetReply + "\r\n"));
            });

            CommandResult result = session
                .ExecuteAsync(TunerCommand.Get(), TimeSpan.FromMilliseconds(500))
                .GetAwaiter().GetResult();

            feed.GetAwaiter().GetResult();
            Equal(CommandOutcome.Ok, result.Outcome);
            Equal(13, result.Report.Count);
        });

        Run("会话：断线让等待中的命令以 Disconnected 结束", () =>
        {
            var session = new TunerSession();
            session.WriteBytes = _ => true;

            Task disconnect = Task.Run(async () =>
            {
                await Task.Delay(40);
                session.NotifyDisconnected();
            });

            CommandResult result = session
                .ExecuteAsync(TunerCommand.Set(new PidAssignment("u_kp", 300)), TimeSpan.FromMilliseconds(2000))
                .GetAwaiter().GetResult();

            disconnect.GetAwaiter().GetResult();
            Equal(CommandOutcome.Disconnected, result.Outcome);
        });

        Run("13 个参数的极值命令行都不超过 95 字符", () =>
        {
            foreach (PidParameterDefinition definition in PidParameterCatalog.All)
            {
                foreach (double value in new[] { definition.Min, definition.Max })
                {
                    TunerCommand command = TunerCommand.Set(new PidAssignment(definition.Key, value));
                    True(
                        command.Text.Length <= ProtocolInfo.FirmwareMaxLineLength,
                        definition.Key + "=" + value + " 命令行过长：" + command.Text);
                }
            }
        });

        Console.WriteLine();
        Console.WriteLine("通过 " + _passed + " 项，失败 " + _failed + " 项。");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action action)
    {
        try
        {
            action();
            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("[FAIL] " + name);
            Console.WriteLine("       " + ex.Message);
        }
    }

    private static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception("期望 <" + expected + ">，实际 <" + actual + ">");
        }
    }

    private static void Near(double expected, double actual, double tolerance)
    {
        if (Math.Abs(expected - actual) > tolerance)
        {
            throw new Exception("期望 " + expected + "，实际 " + actual + "，容差 " + tolerance);
        }
    }

    private static void Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new Exception("期望抛出 " + typeof(TException).Name + "，但没有抛。");
    }
}
