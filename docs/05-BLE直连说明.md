# BLE 直连说明（WHEELTEC-IOS）

> 结论：你这块 **WHEELTEC-IOS 是 BLE（GATT）模块，不是经典蓝牙 SPP**。
> Windows 不会给它 COM 口，所以 `SerialPort` 那条路走不通；
> 但它的 GATT 服务就是标准 BLE 串口透传（FFE0/FFE1），可以直连。
> 我把上位机加了一条 BLE 通道，**PID 协议一个字节没改**。

---

## 1. 实测到的模块信息（带证据）

用 `tools/BleProbe` 扫描并枚举 GATT（只读，不写数据）：

```
WHEELTEC-IOS  [7AA71A0810B8]  -61dBm
adv 服务 = 0000ffe0, 0000fee7

[服务] 00001800  (Generic Access)   —— 2a00/2a01/2a02/2a04，只读
[服务] 00001801  (Generic Attribute) —— 2a05 Indicate
[服务] 0000ffe0  ← 透传服务
   - 特征 0000ffe1  属性 = WriteWithoutResponse, Write, Notify   ← 收发都走它
   - 特征 0000ffe2  属性 = WriteWithoutResponse, Write
```

- 连接后协商 **MTU = 136**（一次最多写 133 字节；默认 MTU 23 时是 20 字节）。
- 实测：`get\r\n`（5 字节）可以正常写入；连续两次连接/断开都成功。

**这就是 HM-10 / JDY 那一套 BLE 串口透传**：中心设备往 FFE1 写 = 模块从 UART 发出去；
模块从 UART 收到 = FFE1 notify 上来。所以字节语义和串口完全一样。

---

## 2. 程序里怎么用

1. 「连接方式」选 **蓝牙 (BLE)**（默认就是这个）；
2. 点 **扫描 BLE**（约 6 秒，只读广播，不配对）；
3. 「蓝牙设备」里选 **WHEELTEC-IOS [地址] RSSI**（会自动优先选中它）；
4. 点 **连接** —— 状态栏变绿 `已连接 WHEELTEC-IOS (BLE)`；
5. 点 **读取全部参数**，能拿到 13 个值就说明整条链路通了。

不需要在 Windows 设置里"配对"BLE 设备——GATT 直连即可。系统设置里那个
"请尝试重新连接设备"是 Windows 想建立经典蓝牙/配对连接，与我们的 GATT 连接无关。

---

## 3. 链路前提（BLE 只解决 Windows 这一段）

1. **模块 ↔ 单片机 UART**：固件 USART3 当前是 **230400-8-N-1**，模块 UART 必须同步设成 230400，否则一个字节都不通。
2. **接线**：模块 `TXD → PB11（USART3_RX）`、`RXD → PB10（USART3_TX）`、`GND` 共地（交叉！）。
3. **固件**：必须是这版跑 USART3 的固件，且 `app_task_PID_Tuner()` 在主循环里被执行。

如果连上后一条数据都没有，程序会在 3 秒后提示，并按上面三点排查。

---

## 4. 实现要点（`src/BalanceCar.PidTuner.App/Transport/`）

| 文件 | 作用 |
|---|---|
| `IByteTransport.cs` | 字节通道接口：`DataReceived / Faulted / Closed / Write / Close` |
| `SerialTransport.cs` | 虚拟串口（经典蓝牙 SPP / USB 串口） |
| `BleTransport.cs` | BLE GATT：FFE0/FFE1，Notify 订阅 + 按 MTU 分片写 |
| `BleScanner.cs` | 只读广播扫描，WHEELTEC 排最前 |

设计上和串口完全对称：

- **写入**：按 `MaxPduSize - 3` 分片，`WriteWithoutResponse` 优先，队列串行化；
- **接收**：FFE1 的 `ValueChanged` → 原样抛给 `LineFramer`（半帧/粘帧照旧）；
- **掉线**：监听 `ConnectionStatusChanged`，断开就 `Faulted + Closed`，界面显示"链路异常"；
- **重连**：Windows 对 GATT 有缓存，短时间重连常报 `AccessDenied`，所以内部**自动重试一次**（间隔 700 ms），并完整释放 `GattDeviceService` / `GattSession`。

协议层（`TunerSession`）只依赖 `IByteTransport`，所以两种通道可以随时切换。

---

## 5. 排查工具：`tools/BleProbe`

```powershell
# 扫描 + 打印 WHEELTEC 的 GATT 结构（只读）
dotnet run --project tools\BleProbe -c Release -- 12

# 用上位机同一套 BleTransport 真连一次，发一条 get，看看有没有回包
dotnet run --project tools\BleProbe -c Release -- transport
```

`transport` 模式实测输出（模块没接单片机时）：

```
找到：WHEELTEC-IOS  [7AA71A0810B8]  -62dBm
已连接：BLE：WHEELTEC-IOS  MTU=136
已发送 5 字节：get\r\n，等待 5 秒看回包…
收到 0 字节：(无)
正常关闭。
```

如果 `transport` 能连上、而界面连不上，多半是界面里选错了设备或上一次连接没释放。

---

## 6. 常见问题

| 现象 | 原因 | 处理 |
|---|---|---|
| 扫描不到 WHEELTEC | 模块没上电 / 已被手机 APP 占着（BLE 一般只允许一个中心）/ 超出范围 | 关掉手机蓝牙或退出 APP，靠近再扫 |
| 连上但超时、没有回读 | 接线（`TXD→PB11`、`RXD→PB10`、共地）或固件没跑 USART3 调参任务 | 按第 3 节排查 |
| 连接报 `AccessDenied` | 上一次 GATT 会话未释放 | 程序已自动重试；仍失败就等 2 秒再点 |
| 设备列表里没有 WHEELTEC，只有 BYD1/BT04-A 等 | 模块没在广播 | 程序不会再自动选别的设备；请别乱连 |
