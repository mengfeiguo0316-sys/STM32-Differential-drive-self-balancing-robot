/************************************************
 * Developer : Gonk
 * Version   : V1.0.0
 * Updated   : 2026-12-01
 *
 * Description:USART3 字节流传输适配层（BSP，蓝牙透传模块，230400-8-N-1）
 *             注意：此波特率必须与蓝牙模块（JDY-33）自身的 UART 波特率一致。
 *             - 接收：中断逐字节入环形缓冲区，应用层从缓冲区取数据
 *             - 发送：阻塞式发送，供调参协议回复使用
 *             - 只负责“搬运字节”，不解析任何协议
 *
 * 依赖：MX_USART3_UART_Init() 必须先完成初始化，
 *       然后才能调用 UART_Port_Init()。
 ************************************************/
#ifndef __UART_PORT_H
#define __UART_PORT_H

#include <stdint.h>

#define UART_PORT_RX_BUF_SIZE    256U   /* 必须是 2 的幂 */
#define UART_PORT_TX_TIMEOUT_MS  500U   /* 230400 波特率下 get 回复约 8ms，留足余量 */

/* 初始化：清空接收缓冲区并使能串口接收中断 */
void UART_Port_Init(void);

/* 主循环调用：从接收缓冲区取出最多 max_len 字节，返回实际取出的字节数 */
uint16_t UART_Port_Read(uint8_t *dst, uint16_t max_len);

/* 当前接收缓冲区中可读的字节数 */
uint16_t UART_Port_Available(void);

/* 阻塞发送；超时时间 UART_PORT_TX_TIMEOUT_MS */
void UART_Port_Write(const uint8_t *data, uint16_t len);

/* 接收缓冲区溢出次数（每丢一个字节计一次），用于诊断 */
uint32_t UART_Port_GetRxOverflowCount(void);

#endif /* __UART_PORT_H */
