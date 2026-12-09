/************************************************
 * Developer : Gonk
 * GitHub    : https://github.com/mengfeiguo0316-sys
 * Email     : mengfeiguo0316@gmail.com or 2250513147@qq.com
 * Phone     : 199 5063 9665
 *
 * Version   : V1.0.0
 * Updated   : 2026-12-9
 *
 * Description: 电池电压，芯片温度测量模块，已做低通滤波,可以自己选择为均值滤波100次求平均。
 *   
 * Copyright (c) 2026 Gonk
 * All rights reserved.
 ************************************************/
#include "Battery.h"
#include "adc.h"


/* DMA 自动搬运缓冲区：[0] = IN11(电池电压), [1] = TempSensor(芯片温度) */
uint16_t s_adc_buf[2]= {0};
static float    s_bat_voltage  = 11.5f; // 滤波后的电池电压 (V)
static float    s_chip_temp    = 25.0f; // 滤波后的芯片温度 (°C)
static uint8_t  s_is_first     = 1;     // 首帧对齐标志

/**
 * @brief  初始化 ADC1（硬件自校准 + 启动 DMA 双通道循环采样）
 */
void Battery_Init(void)
{
    HAL_ADCEx_Calibration_Start(&hadc1);
    HAL_ADC_Start_DMA(&hadc1, (uint32_t *)s_adc_buf, 2);
}

/**
 * @brief  周期更新电池电压与芯片温度（建议在主循环中每 200ms 调用一次）
 */
void Battery_Update(void)
{
    // 计算电池电压
    float raw_volt = ((float)s_adc_buf[0] / 4095.0f) * 3.3f* 11.0f;

    //计算芯片内部温度 
    float temp_v   = ((float)s_adc_buf[1] / 4095.0f) * 3.3f;
    float raw_temp = ((1.43f - temp_v) / 0.0043f) + 25.0f;

    //一阶低通滤波平滑跳动(电池电压会突变)
    if (s_is_first)
    {
        s_bat_voltage = raw_volt;
        s_chip_temp   = raw_temp;
        s_is_first    = 0;
    }
    else
    {
        s_bat_voltage += 0.2f * (raw_volt - s_bat_voltage);
        s_chip_temp   += 0.2f * (raw_temp - s_chip_temp);
    }
}

float Battery_GetVoltage(void)
{
    return s_bat_voltage;
}

float Battery_GetTemp(void)
{
    return s_chip_temp;
}

uint8_t Battery_IsLow(void)
{
    return (s_bat_voltage <11.0f) ? 1 : 0;
}