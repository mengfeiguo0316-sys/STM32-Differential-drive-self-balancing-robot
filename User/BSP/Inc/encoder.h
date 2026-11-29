#ifndef __ENCODER_H
#define __ENCODER_H

#include <stdint.h>

typedef struct
{
    uint16_t count_now;  // 当前计数值
    uint16_t count_last; // 上一次的计数值
    int16_t delta;       // 脉冲变化量（有符号，正数代表正转，负数代表反转）
    float motor_rpm;
    float out_rpm;

    float velocity;
    float velocity_filter;
}encoder_t;

extern encoder_t Encoder_L;
extern encoder_t Encoder_R;

void Encoder_Init(void);
void Encoder_Get_speed();
encoder_t Encoder_GetDebugData(void);
encoder_t Encoder_GetDebugData2(void);
#endif