/************************************************
 * Developer : Gonk
 * GitHub    : https://github.com/mengfeiguo0316-sys
 * Email     : mengfeiguo0316@gmail.com or 2250513147@qq.com
 * Phone     : 199 5063 9665
 *
 * Version   : V1.0.0
 * Updated   : 2026-11-29
 *
 * Description: 编码器测速模块
 *   
 * Copyright (c) 2026 Gonk
 * All rights reserved.
 ************************************************/
#include "encoder.h"
#include "tim.h"
#include "Filter.h"
#include "stm32f1xx_hal_tim.h"
#include <stdint.h>

#define Control_Frequency  200.0f

#define EncoderMultiples   4.0f
#define Encoder_precision  500.0f
#define Reduction_Ratio    30.0f

#define Diameter_67        67.0f
#define PI                 3.1415926f

#define Perimeter (PI * Diameter_67)

encoder_t Encoder_L={0};
encoder_t Encoder_R={0};

/**
 * @brief  编码器初始化函数
 * @param  无
 */
void Encoder_Init(void)
{
    HAL_TIM_Encoder_Start(&htim4,TIM_CHANNEL_ALL);
    HAL_TIM_Encoder_Start(&htim8,TIM_CHANNEL_ALL);
}

/**
 * @brief  编码器速度获取函数
 * @note   
 */
void Encoder_Get_speed()
 {
    Encoder_L.count_now=__HAL_TIM_GET_COUNTER(&htim4);
    Encoder_R.count_now=__HAL_TIM_GET_COUNTER(&htim8);

    //只要5ms内计数不超过半圈（32,768）就能避免溢出丢步问题
    Encoder_L.delta=(int16_t)(Encoder_L.count_now-Encoder_L.count_last);
    Encoder_R.delta=(int16_t)(Encoder_R.count_now-Encoder_R.count_last);

    Encoder_L.count_last=Encoder_L.count_now;
    Encoder_R.count_last=Encoder_R.count_now;

    // 电机轴转速 RPM
    Encoder_L.motor_rpm =(float)Encoder_L.delta * Control_Frequency * 60.0f/ (EncoderMultiples * Encoder_precision);
    Encoder_R.motor_rpm =(float)Encoder_R.delta * Control_Frequency * 60.0f/ (EncoderMultiples * Encoder_precision);

    // 车轮输出轴转速 RPM
    Encoder_L.out_rpm = Encoder_L.motor_rpm / Reduction_Ratio;
    Encoder_R.out_rpm = Encoder_R.motor_rpm / Reduction_Ratio;

    //小车线速度 mm/s
    Encoder_L.velocity = Encoder_L.out_rpm * Perimeter / 60.0f;
    Encoder_R.velocity = Encoder_R.out_rpm * Perimeter / 60.0f;

    //线速度低通滤波
    Encoder_L.velocity_filter =LPF_Update(&LPF_Encoder_L, Encoder_L.velocity);
    Encoder_R.velocity_filter =LPF_Update(&LPF_Encoder_R, Encoder_R.velocity);
 }

//右边调参
encoder_t Encoder_GetDebugData(void)
{
    static encoder_t debug_data;
    debug_data.velocity_filter=Encoder_R.velocity_filter;
    //debug_data.out_rpm=Encoder_R.out_rpm;
    
    return debug_data;
}

//左边调参
encoder_t Encoder_GetDebugData2(void)
{
    static encoder_t debug_data;
    debug_data.velocity_filter=Encoder_L.velocity_filter;
    //debug_data.out_rpm=Encoder_L.out_rpm;
    return debug_data;
}
