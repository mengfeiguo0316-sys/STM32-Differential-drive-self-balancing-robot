/************************************************
 * Developer : claude
 * Version   : V1.0.0
 * Updated   : 2026-12-01
 *
 * Description:USART3 字节流传输适配层实现（蓝牙透传模块，230400-8-N-1）
 *             中断里只做两件事：把收到的字节放入环形缓冲区、
 *             重新挂接下一次接收，协议解析全部留给主循环。
 ************************************************/
#include "uart_port.h"

#include "RingBuffer.h"
#include "usart.h"

static uint8_t      s_rx_storage[UART_PORT_RX_BUF_SIZE];
static RingBuffer_t s_rx_buffer;
static uint8_t      s_rx_byte;      /* HAL 单字节接收目标 */
static uint8_t      s_initialized;

static void UART_Port_StartRx(void)
{
    if (s_initialized == 0U)
    {
        return;
    }

    if (huart3.RxState == HAL_UART_STATE_READY)
    {
        (void)HAL_UART_Receive_IT(&huart3, &s_rx_byte, 1U);
    }
}

void UART_Port_Init(void)
{
    RingBuffer_Init(&s_rx_buffer, s_rx_storage, (uint16_t)sizeof(s_rx_storage));
    s_initialized = 1U;
    UART_Port_StartRx();
}

uint16_t UART_Port_Read(uint8_t *dst, uint16_t max_len)
{
    uint16_t count = 0U;

    if ((dst == NULL) || (max_len == 0U))
    {
        return 0U;
    }

    /* 自愈：若接收因异常停在 READY 状态，这里重新挂接 */
    UART_Port_StartRx();

    while ((count < max_len) && RingBuffer_Get(&s_rx_buffer, &dst[count]))
    {
        count++;
    }

    return count;
}

uint16_t UART_Port_Available(void)
{
    return RingBuffer_Count(&s_rx_buffer);
}

void UART_Port_Write(const uint8_t *data, uint16_t len)
{
    if ((data == NULL) || (len == 0U))
    {
        return;
    }

    (void)HAL_UART_Transmit(&huart3, data, len, UART_PORT_TX_TIMEOUT_MS);
}

uint32_t UART_Port_GetRxOverflowCount(void)
{
    return RingBuffer_GetOverflowCount(&s_rx_buffer);
}

/* ================= HAL 回调（弱符号重定义） ================= */

/**
 * @brief  单字节接收完成：入队后立刻重新挂接下一次中断接收
 * @note   HAL_UART_Receive_IT 在回调前已把 RxState 恢复为 READY
 */
void HAL_UART_RxCpltCallback(UART_HandleTypeDef *huart)
{
    if ((huart->Instance != USART3) || (s_initialized == 0U))
    {
        return;
    }

    (void)RingBuffer_Put(&s_rx_buffer, s_rx_byte);
    UART_Port_StartRx();
}

/**
 * @brief  串口错误回调
 * @note   仅当接收被 HAL 终止（RxState == READY，典型为溢出 ORE）时，
 *         先清错误标志再重新挂接；PE/NE/FE 等非阻塞错误由 HAL 继续接收，
 *         此时 RxState 仍为 BUSY_RX，不能读 DR，否则会吞掉下一个字节。
 */
void HAL_UART_ErrorCallback(UART_HandleTypeDef *huart)
{
    if ((huart->Instance != USART3) || (s_initialized == 0U))
    {
        return;
    }

    if (huart->RxState == HAL_UART_STATE_READY)
    {
        __HAL_UART_CLEAR_OREFLAG(huart);    /* 读 SR + DR，清除 PE/FE/NE/ORE */
        UART_Port_StartRx();
    }
}
