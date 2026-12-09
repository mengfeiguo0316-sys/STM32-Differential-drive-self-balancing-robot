/************************************************
 * Developer : Gonk
 * GitHub    : https://github.com/mengfeiguo0316-sys
 * Email     : mengfeiguo0316@gmail.com or 2250513147@qq.com
 * Phone     : 199 5063 9665
 *
 * Version   : V1.0.0
 * Updated   : 2026-12-7
 *
 * Description: 超声波测距模块驱动，使用 TIM2 的输入捕获功能测量回波脉冲宽度，计算距离。
 *   
 * Copyright (c) 2026 Gonk
 * All rights reserved.
 ************************************************/
#include "Delay.h"
#include "HC-SR04.h"
#include "stm32f1xx_hal_tim.h"
#include "tim.h"

volatile float distance = 999.0f; // 超声波测距模块测得的距离，单位：cm
static volatile uint8_t hc_updated  = 0;      // 本周期是否收到回波标志

/**
 * @brief  初始化 HC-SR04 超声波测距模块
 * @param  无
 */
void HC_SR04_Init(void)
{
    HAL_TIM_Base_Start(&htim2);
    HAL_TIM_IC_Start_IT(&htim2, TIM_CHANNEL_1);//捕获到下降沿（结束信号），计算距离
    HAL_TIM_IC_Start(&htim2, TIM_CHANNEL_2);
}

/**
 * @brief  触发 HC-SR04 超声波测距模块发射超声波
 * @param  无
 */
void HC_SR04_Trig(void)
{
    if (!hc_updated) distance = 999.0f; // 上一轮 60ms 没收到有效回波，自动复位
    hc_updated = 0;

    HAL_GPIO_WritePin(Trig_GPIO_Port, Trig_Pin, GPIO_PIN_SET);
    Delay_us(20); // 发送 50us 的高电平脉冲
    HAL_GPIO_WritePin(Trig_GPIO_Port, Trig_Pin, GPIO_PIN_RESET);
    __HAL_TIM_SET_COUNTER(&htim2, 0); // 计数器清零，重新计数
}

/**
 * @brief   超声波测距模块捕获中断回调函数
 */
 void HAL_TIM_IC_CaptureCallback(TIM_HandleTypeDef *htim)
 {
    if(htim->Instance == TIM2)
    {
        if(htim->Channel == HAL_TIM_ACTIVE_CHANNEL_1) // 捕获到下降沿（结束信号），计算距离
        {
            uint32_t cnt1=HAL_TIM_ReadCapturedValue(htim, TIM_CHANNEL_1);
            uint32_t cnt2=HAL_TIM_ReadCapturedValue(htim, TIM_CHANNEL_2);
            uint16_t pulse = (uint16_t)(cnt1 - cnt2);
            // 过滤 2cm 以内毛刺与 4.25m 以上超量程
            if (pulse >= 115 && pulse <= 25000)
            {
                 distance= pulse * 0.017f;
                 hc_updated = 1; // 本周期收到有效回波标志
            }
        }
    }
 }


