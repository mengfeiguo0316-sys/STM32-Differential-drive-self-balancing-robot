# PID 串口参数整定模块使用说明（精简版）

面向对象：本工程（STM32F103 + USART1 + 平衡车 PID）的开发者。
目标：不改动现有控制代码，通过 USART1 短命令在线修改全局参数对象 `Car_PID`。

---

## 1. 模块组成

新增文件全部位于 `User/` 下，CMake 会自动收集，无需修改 `CMakeLists.txt`。

| 文件 | 层次 | 职责 |
|------|------|------|
| `User/Middleware/Inc/RingBuffer.h`<br>`User/Middleware/Src/RingBuffer.c` | Middleware | 单生产者/单消费者环形缓冲区，纯数据结构 |
| `User/BSP/Inc/uart_port.h`<br>`User/BSP/Src/uart_port.c` | BSP | USART1 中断接收 → 环形缓冲区；阻塞发送；串口错误恢复 |
| `User/Middleware/Inc/PID_Tuner.h`<br>`User/Middleware/Src/PID_Tuner.c` | Middleware | 短命令解析，**直接读写 `Car_PID`**，不含任何 HAL/串口头文件 |
| `User/APP/Src/app_tasks.c`（你已有的文件） | APP | 只保留 `UART_Port_Init()`、`PID_Tuner_Init()` 和 `app_task_PID_Tuner()` 调度代码 |

数据流：

```
USART1 接收中断 ──► RingBuffer（中断只入队 1 字节）
                        │
主循环 app_task_PID_Tuner ──► PID_Tuner 解析 ──► Car_PID
                        │
                        └──► UART_Port_Write ──► USART1 发送（ok / err / get 结果）
```

设计要点：

- **中断只搬数据**：接收中断只把字节放进环形缓冲区并重新挂接收，协议解析全部在主循环。
- **直接使用 Car_PID**：`PID_Tuner.c` 通过 `#include "PID.h"` 直接给 `Car_PID` 的字段赋值，**没有参数描述表、`offsetof`、别名表或默认值快照**。
- **模块状态全部内部化**：行缓冲、发送函数等状态都是 `PID_Tuner.c` 内的 `static` 变量，头文件不暴露任何结构体；参数本身只存在于 `Car_PID` 中。
- **先校验后写入**：一行中有多个赋值时，先整行校验，全部合法才统一写入；有任何一个非法就回复 `err` 且一个都不改。

---

## 2. 集成步骤

> 本工程已经按下面的方式接好：`app_tasks.c` 负责组装，`main.c` 负责轮询。新工程或重新生成工程时照下面加即可。

### 第 1 步：在 app_tasks.c 中组装

```c
#include "PID.h"
#include "PID_Tuner.h"
#include "uart_port.h"

void app_Tasks_Init(void)
{
    /* ... 其他初始化 ... */
    Balance_PID_Init();
    UART_Port_Init();                     /* 启动 USART1 接收中断 */
    PID_Tuner_Init(UART_Port_Write);      /* 绑定发送函数，参数对象固定为 Car_PID */
    /* ... 其他初始化 ... */
}

void app_task_PID_Tuner(void)
{
    uint8_t  chunk[32];
    uint16_t len = UART_Port_Read(chunk, (uint16_t)sizeof(chunk));

    if (len > 0U)
    {
        PID_Tuner_Feed(chunk, len);
    }
}
```

### 第 2 步：主循环轮询

在 `Core/Src/main.c` 的 `while (1)` 中调用：

```c
app_task_PID_Tuner();
```

`UART_Port_Init()` 必须在 `MX_USART1_UART_Init()` 之后调用；放在 `app_Tasks_Init()` 内天然满足。

### 第 3 步：编译

- CMake 工程：直接构建即可，`User/` 下的新文件由 `GLOB_RECURSE` 自动收集。
- 如果使用 Keil/其他 IDE：手动把 3 个新增 `.c` 文件（`RingBuffer.c`、`uart_port.c`、`PID_Tuner.c`）加入工程，并把对应的 `Inc` 目录加入头文件路径。

> 注意：`app_task_PID_Tuner()` 不要写在带 `PERIODIC(...)` 宏的函数后面——该宏在时间未到时直接 `return`，后面的代码不会执行。

---

## 3. 硬件与串口设置

| 项目 | 配置 |
|------|------|
| 串口 | USART1（PA9 = TX，PA10 = RX） |
| 参数 | 115200，8 数据位，无校验，1 停止位，无流控 |
| 电平 | 3.3 V TTL，USB-TTL 模块的 RX 接 PA9，TX 接 PA10，GND 共地 |
| 行尾 | 推荐 `CRLF`（`\r\n`）；单独 `\r`、`\n` 也可 |
| 编码 | 命令与回复均为 ASCII |
| 单行长度 | 最多 95 个可见字符 |

串口助手勾选“发送新行/加回车换行”即可。

---

## 4. 参数名与命令

### 4.1 参数短名对照表

| 短名 | `Car_PID` 字段 | 类型 | 允许范围 | 说明 |
|------|----------------|------|----------|------|
| `u_kp` | `Upright_Kp` | float | -10000 ~ 10000 | 直立环 P |
| `u_kd` | `Upright_Kd` | float | -10000 ~ 10000 | 直立环 D |
| `v_kp` | `Velocity_Kp` | float | -10000 ~ 10000 | 速度环 P |
| `v_ki` | `Velocity_Ki` | float | -10000 ~ 10000 | 速度环 I |
| `t_kp` | `Turn_Kp` | float | -10000 ~ 10000 | 转向环 P |
| `t_kd` | `Turn_Kd` | float | -10000 ~ 10000 | 转向环 D |
| `zero` | `Mech_Zero` | float | -90 ~ 90 | 机械中值 |
| `dead` | `Motor_Deadzone` | int | 0 ~ 3599 | 电机死区补偿 |
| `pwm_max` | `PWM_Max` | int | 0 ~ 3599 | PWM 限幅 |

说明：

- **`v_kd` 暂不支持**：当前 `Balance_PID_t` 的速度环只有 `Velocity_Kp`、`Velocity_Ki`、`Velocity_Integral`（PI 控制），没有 `Velocity_Kd` 字段。如果以后在 `PID.h` 中加入 `float Velocity_Kd;`，只需在 `PID_Tuner.c` 的 `ApplyAssignment()` 里照抄一行映射即可。
- `Velocity_Integral` 是积分状态量，不提供直接赋值；`default` 或重新上电会清零。
- 各参数的允许范围直接写在 `PID_Tuner.c` 的 `ApplyAssignment()` 里，需要调整时改对应常数即可。
- `pwm_max` 目前只修改 `Car_PID.PWM_Max`，但 `PID.c` 的 `Upright_Control_5ms()` 里限幅写死为 `3599`，**该字段暂时不影响控制**。若要生效，请把 `PID.c` 中的 `3599` 换成 `Car_PID.PWM_Max`。
- `v_kp`、`v_ki`、`t_kp`、`t_kd` 目前只是存储，等对应的速度环/转向环代码实现后才会被读取。
- 参数修改在下一个 5 ms 直立环控制周期生效；不会保存到 Flash，掉电/复位后回到 `Balance_PID_Init()` 中的值。

### 4.2 赋值命令

格式：`短名=数值`，一行可以写 1~5 个，用逗号分隔。成功回复 `ok`，失败回复 `err`。

```text
u_kp=220
```
```text
u_kp=220,u_kd=2.5
```
```text
u_kp=220, u_kd=2.5, dead=155
```
```text
v_kp=20,v_ki=1.2
```

规则：

- 一行最多 **5** 个赋值，超过 5 个回复 `err`，一个都不改。
- 允许 `=`、`,` 两侧有空格。
- 参数名区分大小写，请使用表中的小写短名。
- 整型参数（`dead`、`pwm_max`）不能写小数，例如 `dead=155.5` 会回复 `err`。
- 一行中任何一个名字/数值非法，整行都回复 `err`，**所有参数保持原值**（先整行校验，再统一写入）。

### 4.3 查询与默认值

| 命令 | 作用 | 回复 |
|------|------|------|
| `get` | 查询当前参数 | 一行 `短名=值`，逗号分隔 |
| `default` | 恢复默认值 | 调用 `Balance_PID_Init()` 后回复 `ok` |

`get` 回复示例：

```text
u_kp=200.000,u_kd=2.000,v_kp=0.000,v_ki=0.000,t_kp=0.000,t_kd=0.000,zero=2.000,dead=155,pwm_max=3599
```

### 4.4 错误回复

所有错误统一回复：

```text
err
```

可能原因：参数名不存在、数值不是合法数字、超出允许范围、整型参数写了小数、缺少 `=`、单行超过 5 个赋值、单行超过 95 字符。

---

## 5. 建议的整定流程

1. 把车抬起或放在支架上，车轮悬空。
2. 发送 `get` 确认能收到参数行（同时验证接线和波特率）。
3. 直立环先 P 后 D：先 `u_kd=0`，逐步增大 `u_kp` 到能回正但略有晃动；再增大 `u_kd` 抑制晃动。
   ```text
   u_kd=0
   u_kp=200
   u_kp=230,u_kd=3
   get
   ```
4. 实现速度环代码后，再调 `v_kp`、`v_ki`；实现转向环后调 `t_kp`、`t_kd`。
5. `Mech_Zero`：让车静止在机械平衡点，读取融合后的 `pitch`，用 `zero=<该值>` 写入。
6. 整定满意后，把最终值手动写回 `User/Middleware/Src/PID.c` 的 `Balance_PID_Init()`，否则复位后会丢失。

---

## 6. 与 VOFA+ 共用 USART1

调参器和 VOFA+ 遥测共用 USART1：调参器收命令，VOFA+ 发遥测，方向不同，可以同时工作。

- 串口助手里会同时看到 VOFA+ 的 `pitch,pitch_g` 数据行和调参器的 `ok/err`，属正常现象。
- 想要干净输出时，可临时把 `User/Middleware/Inc/VOFA+.h` 里的 `VOFA_PLUS_ENABLE` 改为 `0`。
- 同一个串口不能被两个上位机同时打开。

---

## 7. 实现细节与注意事项

1. **接收中断**：`UART_Port_Init()` 用 `HAL_UART_Receive_IT()` 启动逐字节接收；`HAL_UART_RxCpltCallback()` 入环形缓冲区后立即重新挂接。
2. **错误恢复**：`HAL_UART_ErrorCallback()` 中，若 HAL 因溢出（ORE）终止接收，先用 `__HAL_UART_CLEAR_OREFLAG()` 清标志再重新挂接；PE/NE/FE 等非阻塞错误不读 DR，避免吞字节。
3. **回调占用**：`HAL_UART_RxCpltCallback` / `HAL_UART_ErrorCallback` 是 HAL 弱符号，本模块给出强定义。若以后别处也要定义，请合并逻辑，否则会重复定义。
4. **缓冲区**：`UART_PORT_RX_BUF_SIZE = 256`，可用 255 字节；主循环每次取 32 字节解析，正常不会溢出。溢出字节会被丢弃并计数，可用 `UART_Port_GetRxOverflowCount()` 在调试器查看。
5. **发送方式**：回复使用阻塞式 `HAL_UART_Transmit`，超时 100 ms，只在主循环调用，不影响 5 ms 控制中断。不要在中断里调用 `UART_Port_Write()`。
6. **参数并发**：写入在主循环、读取在 EXTI 中断，32 位对齐读写是原子的；不会读到半个 float。
7. **`default`**：直接调用你的 `Balance_PID_Init()`，因此和复位后的初始参数完全一致，同时清零 `Velocity_Integral`。
8. **中断优先级**：MPU6050 的 EXTI 中断里做了约 1.4 ms 的软件 I2C 采样（200 Hz），其 NVIC 优先级必须**低于** USART1，否则这段时间内串口接收得不到服务，115200 下会持续丢字节/触发 ORE，表现为 `get` 大多回复 `err` 或干脆没回复。当前优先级：USART1 = 0、SysTick = 1、EXTI9_5 = 2（`Balance_car.ioc` 与 `gpio.c` 同步修改）。

---

## 8. 常见问题排查

| 现象 | 排查方向 |
|------|----------|
| 发命令无回复 | ① `UART_Port_Init()` / `PID_Tuner_Init()` 是否调用；② `app_task_PID_Tuner()` 是否在主循环；③ TX/RX 是否交叉、共地；④ 波特率是否 115200；⑤ USART1 全局中断是否使能 |
| 回复 `err` | 用 `get` 查看参数名；检查是否小写、是否有 `=`、是否超过 5 个赋值/95 字符、整型是否写了小数、数值是否超范围 |
| `get`/`default` 大多回复 `err`、偶尔没回复、偶尔正确 | 典型是串口接收丢字节：确认 EXTI9_5 优先级低于 USART1（见第 7 节第 8 条）；`UART_Port_GetRxOverflowCount()` 增长也说明接收被中断饿死 |
| 回复乱码 | 串口助手波特率/停止位/校验位；HEX 显示模式误开 |
| 回复中混着 `数字,数字` 行 | VOFA+ 遥测共用串口，属正常；需要干净输出时临时关闭 `VOFA_PLUS_ENABLE` |
| 修改后控制无变化 | 速度环/转向环参数或 `pwm_max` 目前尚未被控制代码读取；用 `get` 确认写入值 |
| 上电后参数回到旧值 | 本模块不做 Flash 存储；把最终值写回 `Balance_PID_Init()` |
| 编译报 `multiple definition of HAL_UART_RxCpltCallback` | 工程里另有文件定义了同名回调，按第 7 节第 3 条合并 |

---

## 9. 快速命令卡片

```text
get
u_kp=220
u_kp=220,u_kd=2.5
u_kp=220, u_kd=2.5, dead=155
v_kp=20,v_ki=1.2
zero=2.0
default
```
