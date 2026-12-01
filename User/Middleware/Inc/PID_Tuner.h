/************************************************
 * Developer : Gonk
 * Version   : V2.1.0
 * Updated   : 2026-12-01
 *
 * Description:PID 参数整定协议模块（精简版）
 *             模块内部直接读写 Car_PID，状态全部为 PID_Tuner.c 内的
 *             static 变量，头文件不暴露任何结构体。
 *
 *             命令示例：
 *               u_kp=220,u_kd=2.5
 *             修改成功回复 "ok"，失败回复 "err"。
 ************************************************/
#ifndef __PID_TUNER_H
#define __PID_TUNER_H

#include <stdint.h>

/* 输出通道：由上层注入，例如 UART_Port_Write */
typedef void (*PID_Tuner_WriteFn)(const uint8_t *data, uint16_t len);

/**
 * @brief 初始化调参器并绑定发送函数
 * @param write 回复输出函数，通常传 UART_Port_Write
 */
void PID_Tuner_Init(PID_Tuner_WriteFn write);

/**
 * @brief 喂入一段串口数据（主循环调用）
 */
void PID_Tuner_Feed(const uint8_t *data, uint16_t len);

#endif /* __PID_TUNER_H */
