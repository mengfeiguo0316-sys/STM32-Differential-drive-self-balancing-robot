# BalanceCar.PidTuner — Balance_car 的无线 PID 调参上位机

C# / .NET 8 / WinForms 桌面程序，用来替换原来的有线串口：
**模块（WHEELTEC-IOS，BLE）→ 本软件**，协议完全沿用你主工程里已经写好的 `PID_Tuner.c`。

- 主工程：`C:\Users\Gonk\Desktop\Balance_car`（**未改动任何文件**）
- 参考工程：`C:\Users\Gonk\Desktop\WHEELTEC B585 平衡小车-HAL库cube版`（只用于了解芯片/外设，协议完全不同，未套用）

> **重要：这块模块是 BLE，不是经典蓝牙串口。** Windows 不会给它 COM 口，
> 所以程序默认走 **BLE GATT 直连**（服务 FFE0 / 特征 FFE1），不需要配对、不需要 COM 口。
> 串口通道保留着，用于经典 SPP 模块或 USB 串口。详见 [`docs/05-BLE直连说明.md`](docs/05-BLE直连说明.md)。

![界面](docs/ui-connected.png)

<sub>未连接状态：[ui-main.png](docs/ui-main.png)（速度环分页）</sub>

---

## 1. 现在能做什么

| 功能 | 状态 | 说明 |
|---|---|---|
| **BLE 直连**（扫描 → 选 WHEELTEC-IOS → 连接） | ✅ | 实测连上并成功写入 `get\r\n`，MTU 136 |
| 串口连接（COM 口刷新、**230400-8-N-1**、蓝牙端口自动标注） | ✅ | 给经典 SPP / USB 串口留的通道 |
| **直立环 / 速度环 / 转向环 三个分页** | ✅ | 点哪个环就只显示该环的参数 |
| **遥控页（摇杆）** | ✅ | 摇杆 → `v_speed`/`t_turn`，20 Hz 下发；松手/切页/失焦/断线自动停 |
| 读取全部参数（`get`） | ✅ | **13 个参数**整行回读，填"小车回读"列 |
| 逐参数下发（`set`） | ✅ | `ok / err / 超时` 三种结果严格区分 |
| 恢复固件默认值（`default`） | ✅ | 二次确认（13 个参数全部复位） |
| **接收数据框** | ✅ | 按行显示收到的数据（`ok`、13 字段回读行…），可暂停/清空 |
| 文本 / 十六进制收发日志、暂停滚动、清空、导出 | ✅ | 每行带时间戳；`\r` `\n` 显式可见 |
| 本地保存 / 载入参数 JSON | ✅ | 只写本机文件，**不是**写入小车 Flash |
| 写入小车 Flash | ❌ | 协议没有 `save` 命令，界面上不提供 |
| 实时曲线 | — | 已去掉，改用"接收数据"直接看原始行 |

**协议事实**（详见 [`docs/01-协议核对.md`](docs/01-协议核对.md)）：

- **USART3，230400-8-N-1**（当前配置，界面可改），经蓝牙透传；ASCII 行 + 结束符。
- 命令只有 `get` / `default` / `key=value[,...]`（一行 ≤5 项、≤95 字符），**无校验、无序号**。
- 13 个参数分三个环：直立环（`u_kp u_kd zero`）、速度环（`v_kp v_ki v_s_kp v_s_ki v_speed`）、转向环（`t_kp t_kd t_turn t_yaw bt`）。
- `pwm_max`、`dead` 已被固件删除，发了会 `err`。

---

## 2. 运行

需要 **.NET 8 Windows Desktop Runtime**（本机已安装 8.0.31），系统 **Windows 10 2004 (19041) 及以上**（BLE 直连用到 WinRT 蓝牙 API）。

```powershell
# 直接运行已编译的版本
.\src\BalanceCar.PidTuner.App\bin\Release\net8.0-windows10.0.19041.0\BalanceCar.PidTuner.exe

# 或者从源码构建
dotnet build BalanceCar.PidTuner.sln -c Release
```

> 若目标机器没有 .NET 8，可发布自包含版本：
> `dotnet publish src\BalanceCar.PidTuner.App -c Release -r win-x64 --self-contained true`

### 无线连接：为什么是 BLE，不是 COM 口

实测（`tools/BleProbe` 扫描并枚举 GATT）你这块模块：

```
WHEELTEC-IOS  [7AA71A0810B8]
[服务] 0000ffe0  ← 透传服务
   - 特征 0000ffe1  属性 = WriteWithoutResponse, Write, Notify   ← 收发都走它
   - 特征 0000ffe2  属性 = Write
连接后 MTU = 136
```

这是 HM-10 / JDY 那套 **BLE 串口透传**，**Windows 不会给它 COM 口**，所以：

- 程序默认走 **BLE GATT 直连**：扫描 → 选中 WHEELTEC-IOS → 连接（不需要在系统设置里配对）；
- 写 FFE1 = 模块从 UART 发出去；FFE1 的 Notify = 模块从 UART 收到的东西；
- 对协议层来说就是一条字节流，`TunerCmd`/`LineFramer` 完全复用 → **PID 协议一个字节没改**。

界面里「连接方式」可以切到 **串口 (COM)**，那是给经典蓝牙 SPP 模块或 USB 串口留的通道
（会自动标注每个 COM 口对应的蓝牙设备名）。

#### 供电/接线

固件已经把调参口放在 **USART3（PB10/PB11）**，界面串口默认 **230400-8-N-1**。
**模块的 UART 波特率必须也是 230400**（两边不一致就一个字节都通不了）。
接线：模块 `TXD → PB11`、`RXD → PB10`、`GND` 共地（**交叉**）。
连上后 3 秒一个字节都没收到，状态栏会直接提示排查方向。

### 在 Visual Studio 里运行

打开 `BalanceCar.PidTuner.sln` 后，**启动项目必须是 `BalanceCar.PidTuner.App`**（可执行）。

- 解决方案里已把 App 排在第一个，首次打开默认就是它；
- 如果之前打开过、VS 缓存了旧选择，会提示 *"无法直接启动带有'类库输出类型'的项目"* ——
  在解决方案资源管理器里右键 **BalanceCar.PidTuner.App → 设为启动项目**（一次性设置，VS 记在 `.vs` 里），再按 F5；
- `BalanceCar.PidTuner.Core` 是类库、`ProtocolTests` 是控制台测试程序，都不要设为启动项目。
- 不想开 VS：**双击根目录的 `启动上位机.cmd`**（没编译过会自动 `dotnet build`，然后直接启动 exe）。
- 不要双击 `src\BalanceCar.PidTuner.Core\BalanceCar.PidTuner.Core.csproj`——那会生成一个只含类库的临时解决方案，必然报同样的错。

---

## 3. 首次使用顺序（详细版见 `docs/02-联调清单.md`）

1. **架空车轮或固定车体**，再给小车通电。
2. 上位机「连接方式」选 **蓝牙 (BLE)** → 点 **扫描** → 选中 **WHEELTEC-IOS** → **连接**。
   连接后会自动发一次只读的 `get`。
3. 看「接收数据」框有没有内容；点 **读取全部参数** 后"小车回读"列应出现 **13 个值**。
4. 先给某个参数发"同值"验通路（例如 `u_kd` 原本 15，就发 15），确认"已确认"且回读一致。
5. 再改真实参数，每次只改一个，改完点 **读取全部参数** 核对。
6. 若连上后 3 秒一个字节都没有：查接线（`TXD→PB11`、`RXD→PB10`、共地）、模块是否透传、固件是否在跑 USART3 调参任务。
   可以用 `dotnet run --project tools\BleProbe -c Release -- transport` 判断是"连不上"还是"连上没数据"。

---

## 4. 工程结构

```
BalanceCar.PidTuner.sln
├─ src/
│  ├─ BalanceCar.PidTuner.Core/          # 纯协议层，不依赖 WinForms / SerialPort
│  │  ├─ Protocol/
│  │  │  ├─ ProtocolInfo.cs              # 波特率、行上限、证据字符串
│  │  │  ├─ PidParameterCatalog.cs       # 13 个参数（三个环）的定义/范围 + 校验与格式化
│  │  │  ├─ PidParameterSet.cs           # 一组参数值
│  │  │  ├─ TunerCommand.cs              # set/get/default 的字节编码
│  │  │  ├─ LineFramer.cs                # 字节流 → 行（半帧/粘帧/超长/非 ASCII）
│  │  │  ├─ TunerLineParser.cs           # 行 → ok/err/回读/遥测/未知
│  │  │  └─ TelemetrySample.cs
│  │  ├─ Session/TunerSession.cs         # 一条命令在飞、超时、断线，绝不重发
│  │  ├─ Session/CommandResult.cs
│  │  └─ Diagnostics/ByteFormatter.cs    # 日志用的 Hex / 转义文本
│  └─ BalanceCar.PidTuner.App/           # WinForms 界面（net8.0-windows10.0.19041.0）
│     ├─ Transport/IByteTransport.cs     # 字节通道接口（BLE / 串口共用）
│     ├─ Transport/BleTransport.cs       # BLE GATT：FFE0/FFE1，Notify + 按 MTU 分片写
│     ├─ Transport/BleScanner.cs         # 只读广播扫描
│     ├─ Transport/SerialTransport.cs    # 独立读/写线程、掉线检测、资源释放
│     ├─ Transport/BluetoothPortRegistry.cs # 串口模式下标注 COM 口对应的蓝牙设备名
│     ├─ Ui/MainForm.cs                  # 连接栏 / 三个环的分页参数区 / 接收数据 / 日志
│     ├─ Ui/ParameterRow.cs              # 待发送 / 最近发送 / 回读 三态
│     ├─ AppSettingsStore.cs             # 本机界面设置
│     └─ Program.cs                      # 入口 + 崩溃日志
├─ tools/BleProbe/                       # BLE 诊断工具：扫描 / GATT 枚举 / transport 自测
├─ tests/BalanceCar.PidTuner.ProtocolTests/   # 17 项断言测试（无第三方框架）
└─ docs/
   ├─ 01-协议核对.md
   ├─ 02-联调清单.md
   ├─ 03-固件缺口与改动建议.md
   ├─ 04-WHEELTEC蓝牙资料核对.md
   └─ 05-BLE直连说明.md
```

### 关键设计

- **传输 / 协议 / 界面三层分离**：`IByteTransport` 只收发字节（BLE 或串口）；`TunerSession` 只拼命令、切行、匹配应答；界面只消费事件。
- **接收按字节流处理**：`LineFramer` 处理半帧、粘帧、CRLF 被拆开、超长行、非 ASCII 噪声（与固件 `FeedByte` 行为一致）。
- **不假装成功**：
  - 固件回 `ok` → "已确认"（绿色）
  - 回 `err` → "整行被拒绝"（红色）
  - 超时 → **"已发送，未确认"**（橙色），不是成功
  - `set` 成功也**不会**更新"小车回读"，只有 `get` 才更新那一列
- **断线不重发**：重连后不会自动发送任何参数，只会在你勾选时自动执行一次只读的 `get`。
- **UI 不阻塞**：BLE/串口读写在后台，界面通过 `BeginInvoke` 更新；关闭窗口会释放连接。
- **文化无关**：所有数值格式化/解析都用 `InvariantCulture`，德语等"小数点是逗号"的系统下也不会发出错误字节。

---

## 5. 测试与验证

```powershell
dotnet run --project tests\BalanceCar.PidTuner.ProtocolTests -c Release
```

覆盖：编码字节（`u_kp=220` → `75 5F 6B 70 3D 32 32 30 0D 0A`）、`get`/`default`、
范围与整数校验、固件 `get` 回读行的解析、遥测解析、半帧/粘帧/超长行/非 ASCII、
编码→回读→再解析的一致性、`de-DE` 区域、超时不误判成功、断线、极值命令行长度。

### 已验证 / 未验证

| 项目 | 状态 |
|---|---|
| 解决方案编译（Release，四个项目） | ✅ 0 警告 0 错误 |
| 17 项协议断言测试 | ✅ 全部通过 |
| WinForms 启动、布局、BLE/串口两种模式切换 | ✅ 本机实际启动并截图检查 |
| **BLE 扫描到 WHEELTEC-IOS 并读到 GATT（FFE0/FFE1）** | ✅ `tools/BleProbe` 实测 |
| **BLE 连接（MTU 136）+ 写出 `get\r\n`** | ✅ 实测：连续两次连接/断开都成功 |
| **界面里点"连接"→ BLE 连接 → 发 `get` → 超时提示** | ✅ 用 UI 自动化实测过一遍 |
| 与"已连上模块"的真实小车收发（`ok`/回读/遥测） | ❌ **未做**：模块还没接到单片机，收到 0 字节 |
| 串口模式（经典 SPP / USB） | ⚠️ 代码路径完整，**未接该类设备实测** |
| 参数实际调参效果 | ❌ 未做（与上位机无关，取决于车） |

---

## 6. 文档

- [`docs/01-协议核对.md`](docs/01-协议核对.md)：逐条命令、参数范围、真实报文示例、与商家例程的差异、待确认项
- [`docs/02-联调清单.md`](docs/02-联调清单.md)：BLE 连接、只读验证、单参数验证、排查表
- [`docs/03-固件缺口与改动建议.md`](docs/03-固件缺口与改动建议.md)：Flash 保存、转向环接入、遥测扩充等建议（**均未实施**）
- [`docs/04-WHEELTEC蓝牙资料核对.md`](docs/04-WHEELTEC蓝牙资料核对.md)：官方 C10B 蓝牙教程的代码级事实（USART3/9600 例程、`{...}$` APP 协议）与本工程的差异
- [`docs/05-BLE直连说明.md`](docs/05-BLE直连说明.md)：为什么是 BLE、GATT 服务实测、连接步骤、排查
- [`docs/06-问题复盘-无回复.md`](docs/06-问题复盘-无回复.md)：USART3 调参"完全无回复"的两个根因（旧固件 + 波特率 4 倍错配）与排查顺序
- [`docs/07-遥控说明.md`](docs/07-遥控说明.md)：摇杆页与 `PID.c` 的对应关系、量程、安全行为与限制
