/************************************************
 * Developer : Gonk
 * Version   : V1.0.0
 * Updated   : 2026-12-01
 *
 * Description:单生产者/单消费者字节环形缓冲区(SPSC)
 *             生产者在中断中调用 RingBuffer_Put，
 *             消费者在主循环中调用 RingBuffer_Get。
 *             模块只负责数据搬运，不依赖任何硬件。
 *
 * 注意：容量必须是 2 的幂，且 <= 32768。
 *       可用空间为 capacity - 1 字节（保留一个空位区分满/空）。
 ************************************************/
#ifndef __RINGBUFFER_H
#define __RINGBUFFER_H

#include <stdbool.h>
#include <stdint.h>

typedef struct
{
    uint8_t          *storage;         /* 外部提供的存储区            */
    uint16_t          capacity;        /* 容量，必须是 2 的幂          */
    volatile uint16_t head;            /* 生产者写指针（仅中断中修改） */
    volatile uint16_t tail;            /* 消费者读指针（仅主循环修改） */
    volatile uint32_t overflow_count;  /* 写入时缓冲区满的次数        */
} RingBuffer_t;

/* 初始化/复位：只能在生产者、消费者都停止时调用（例如上电初始化） */
void RingBuffer_Init(RingBuffer_t *rb, uint8_t *storage, uint16_t capacity);
void RingBuffer_Reset(RingBuffer_t *rb);

/* 生产者接口（中断上下文安全） */
bool RingBuffer_Put(RingBuffer_t *rb, uint8_t data);

/* 消费者接口（主循环上下文） */
bool RingBuffer_Get(RingBuffer_t *rb, uint8_t *data);

/* 状态查询 */
uint16_t RingBuffer_Count(const RingBuffer_t *rb);
uint16_t RingBuffer_Free(const RingBuffer_t *rb);
bool     RingBuffer_IsEmpty(const RingBuffer_t *rb);
uint32_t RingBuffer_GetOverflowCount(const RingBuffer_t *rb);

#endif /* __RINGBUFFER_H */
