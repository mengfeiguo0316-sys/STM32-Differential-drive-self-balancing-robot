# 两轮自平衡小车底盘子系统

> STM32F103RCT6 裸机固件 · MPU6050 互补滤波 · JDY33 蓝牙 · C# 上位机位于 [`host` 分支](https://github.com/mengfeiguo0316-sys/STM32-Differential-drive-self-balancing-robot/tree/host)

## 项目简介

本项目是两轮自平衡小车的底盘子系统，面向小车姿态感知、平衡控制、电机驱动和无线控制接口开发。固件基于 STM32F103RCT6，使用 C 与 STM32 HAL 编写，以主循环和中断完成调度，属于裸机版本，不使用 FreeRTOS。

当前姿态融合使用 MPU6050 六轴传感器和一阶互补滤波：陀螺仪提供短期角速度变化，加速度计提供长期姿态参考。项目同时包含底盘 PID 控制、左右轮编码器与电机驱动相关模块。

## 技术栈

| 模块 | 当前方案 |
| --- | --- |
| MCU | STM32F103RCT6 |
| 固件 | C、STM32 HAL、裸机主循环与中断 |
| 姿态传感器 | MPU6050 |
| 姿态融合 | 一阶互补滤波 |
| 底盘控制 | PID 控制、左右轮编码器、电机驱动 |
| 无线通信 | JDY33 蓝牙模块、UART |
| 配套上位机 | C# Windows 桌面界面，见 [`host` 分支](https://github.com/mengfeiguo0316-sys/STM32-Differential-drive-self-balancing-robot/tree/host) |

## 当前实现

- **MPU6050 采集与姿态估算：** 读取加速度计和陀螺仪数据，完成陀螺仪零偏校准，并通过互补滤波计算姿态角。
- **底盘闭环控制：** 结合姿态与左右轮编码器反馈运行 PID 控制，并输出电机控制量。
- **蓝牙控制与调参接口：** 通过 UART 字节流接入 JDY33，支持小车无线控制及参数交互。
- **裸机任务调度：** 周期性控制由中断驱动，通信、模式切换和底盘辅助功能由主循环处理。
- **C# 上位机：** 控制与调试界面代码单独维护在 `host` 分支，与本分支的 STM32 固件分开。

## 代码结构

| 路径 | 内容 |
| --- | --- |
| `Core/` | STM32 初始化、主程序和中断处理 |
| `Drivers/` | STM32 HAL 与 CMSIS 驱动 |
| `User/APP/` | 应用入口、模式切换和任务处理 |
| `User/BSP/` | MPU6050、电机、编码器、串口等板级驱动 |
| `User/Middleware/` | 互补滤波、PID、通信协议及辅助模块 |

## 分支说明

- `dev_gmf`：STM32 小车底盘裸机固件。
- [`host`](https://github.com/mengfeiguo0316-sys/STM32-Differential-drive-self-balancing-robot/tree/host)：配套 C# 上位机界面。

本仓库聚焦底盘子系统当前已实现的功能；项目介绍中的硬件和算法以代码及对应分支为准。
