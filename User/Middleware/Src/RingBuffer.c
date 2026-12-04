/************************************************
 * Developer : claude
 * Version   : V1.0.0
 * Updated   : 2026-12-01
 *
 * Description:单生产者/单消费者字节环形缓冲区(SPSC)实现
 *             生产者（中断）只写 head，消费者（主循环）只写 tail，
 *             配合编译器屏障保证数据先写入、再更新索引。
 ************************************************/
#include "RingBuffer.h"

#include <stddef.h>

/* 防止编译器把数据访问与索引更新重排到屏障两侧 */
#if defined(__GNUC__) || defined(__clang__)
#define RB_COMPILER_BARRIER()  __asm volatile("" ::: "memory")
#elif defined(__CC_ARM)
#define RB_COMPILER_BARRIER()  __schedule_barrier()
#else
#define RB_COMPILER_BARRIER()  do { } while (0)
#endif

void RingBuffer_Init(RingBuffer_t *rb, uint8_t *storage, uint16_t capacity)
{
    if (rb == NULL)
    {
        return;
    }

    /* 容量必须是非零的 2 的幂，否则本模块拒绝工作 */
    if ((storage == NULL) || (capacity == 0U) ||
        ((capacity & (uint16_t)(capacity - 1U)) != 0U))
    {
        rb->storage        = NULL;
        rb->capacity       = 0U;
        rb->head           = 0U;
        rb->tail           = 0U;
        rb->overflow_count = 0U;
        return;
    }

    rb->storage        = storage;
    rb->capacity       = capacity;
    rb->head           = 0U;
    rb->tail           = 0U;
    rb->overflow_count = 0U;
}

void RingBuffer_Reset(RingBuffer_t *rb)
{
    if (rb == NULL)
    {
        return;
    }

    rb->head = 0U;
    rb->tail = 0U;
    rb->overflow_count = 0U;
}

bool RingBuffer_Put(RingBuffer_t *rb, uint8_t data)
{
    uint16_t head;
    uint16_t next;

    if ((rb == NULL) || (rb->storage == NULL) || (rb->capacity == 0U))
    {
        return false;
    }

    head = rb->head;
    next = (uint16_t)((head + 1U) & (uint16_t)(rb->capacity - 1U));

    /* 下一个写位置与读位置重合，说明已满：丢弃新数据并计数 */
    if (next == rb->tail)
    {
        rb->overflow_count++;
        return false;
    }

    rb->storage[head] = data;
    RB_COMPILER_BARRIER();
    rb->head = next;

    return true;
}

bool RingBuffer_Get(RingBuffer_t *rb, uint8_t *data)
{
    uint16_t tail;

    if ((rb == NULL) || (rb->storage == NULL) || (rb->capacity == 0U))
    {
        return false;
    }

    tail = rb->tail;
    if (tail == rb->head)
    {
        return false;   /* 空 */
    }

    RB_COMPILER_BARRIER();
    if (data != NULL)
    {
        *data = rb->storage[tail];
    }
    RB_COMPILER_BARRIER();
    rb->tail = (uint16_t)((tail + 1U) & (uint16_t)(rb->capacity - 1U));

    return true;
}

uint16_t RingBuffer_Count(const RingBuffer_t *rb)
{
    if ((rb == NULL) || (rb->capacity == 0U))
    {
        return 0U;
    }

    /* 索引按容量取模，差值需要用掩码归一化到 [0, capacity-1] */
    return (uint16_t)((rb->head - rb->tail) & (uint16_t)(rb->capacity - 1U));
}

uint16_t RingBuffer_Free(const RingBuffer_t *rb)
{
    uint16_t count;

    if ((rb == NULL) || (rb->capacity == 0U))
    {
        return 0U;
    }

    count = (uint16_t)((rb->head - rb->tail) & (uint16_t)(rb->capacity - 1U));
    return (uint16_t)((rb->capacity - 1U) - count);
}

bool RingBuffer_IsEmpty(const RingBuffer_t *rb)
{
    if ((rb == NULL) || (rb->capacity == 0U))
    {
        return true;
    }

    return (bool)(rb->head == rb->tail);
}

uint32_t RingBuffer_GetOverflowCount(const RingBuffer_t *rb)
{
    if (rb == NULL)
    {
        return 0U;
    }

    return rb->overflow_count;
}
