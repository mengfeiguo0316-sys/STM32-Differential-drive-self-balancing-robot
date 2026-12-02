/************************************************
 * Developer : Gonk
 * GitHub    : https://github.com/mengfeiguo0316-sys
 * Email     : mengfeiguo0316@gmail.com or 2250513147@qq.com
 * Phone     : 199 5063 9665
 *
 * Version   : V1.0.0
 * Updated   : 2026-11-28
 *
 * Description:应用任务管理模块，负责系统主循环与业务任务调度主要管理软实时任务
 * 			   硬实时任务在中断完成保证系统稳定性。
 *   
 * Copyright (c) 2026 Gonk
 * All rights reserved.
 ************************************************/
#include"app_tasks.h"
#include "MPU6050.h"
#include "Filter.h"
#include "fast_math.h"
#include"Delay.h"
#include"VOFA+.h"
#include"Tasks.h"
#include "key.h"
#include "led.h"
#include "AT8236.h"
#include "Encoder.h"
#include "PID.h"
#include "PID_Tuner.h"
#include "uart_port.h"
#include "stm32f1xx_hal.h"

//函数声明
inline static void MPU6050_GetAngle(void);

/************************************************ 应用任务初始化 ************************************************/
void app_Tasks_Init(void)
{
	Delay_Init();
    Filter_Init();
    AT8236_Init();
    Encoder_Init();
    Balance_PID_Init();
    MPU6050_Init();
    UART_Port_Init();//必须在 MX_USART1_UART_Init() 和 Balance_PID_Init() 之后调用，
    PID_Tuner_Init(UART_Port_Write);
    VOFA_Plus_Init();
}

/************************************************软实时任务 主循环轮询************************************************/
void app_task_VOFA_Plus(void)
{
	PERIODIC(MPU6050_Debug, 500);
	VOFA_Plus_SendMPU6050Data();
}

void app_task_VOFA_Plus2(void)
{
	PERIODIC(MPU6050_Debug, 500);
    VOFA_Plus_SendEncoderData();
    VOFA_Plus_SendEncoderData2();
}

void app_task_LED1_TOGGLE(void)
{
	PERIODIC(LED1_TOGGLE, 500);
	BSP_LED_Toggle(LED1);
}

void app_task_Motor_Control(void)
{
    //电机右轮给负，俩轮极性一样。
	PERIODIC(Motor,1000);
    static int left=500;
    static int right=500;
    Motor_Set(left, -right);
}

void app_task_PID_Tuner(void)
{
    uint8_t  chunk[32];
    uint16_t len;

    len = UART_Port_Read(chunk, (uint16_t)sizeof(chunk));
    if (len > 0U)
    {
        PID_Tuner_Feed(chunk, len);
    }
}

/************************************************硬实时任务 中断实时处理************************************************/
/**
 * @brief   MPU6050 数据解算完毕中断回调函数
 */
void HAL_GPIO_EXTI_Callback(uint16_t GPIO_Pin) 
{
    if (GPIO_Pin == GPIO_PIN_9)
    {
        MPU6050_GetAngle(); // 更新姿态角与角速度
        Encoder_Get_speed(); //更新俩轮角速度与线速度
        PID_Control(&mpu6050_data, &Encoder_L, &Encoder_R); // PID 控制
    }
}


/************************************************ 应用层底层依赖函数 ************************************************/
/**
 * @brief  更新 MPU6050 融合后的三轴姿态角（单位：°）和角速度（单位：°/s）
 */
inline static void MPU6050_GetAngle(void)
{
    MPU6050_GetPhysical();

    //加速度计低通预处理
    float clean_ax = LPF_Update(&Filter_AccelX, mpu6050_data.ax);
    float clean_ay = LPF_Update(&Filter_AccelY, mpu6050_data.ay);
    float clean_az = LPF_Update(&Filter_AccelZ, mpu6050_data.az);

    
    mpu6050_data.pitch = -CF_Update(&pitch, clean_ay, clean_az, mpu6050_data.gx);  // Y加速度 + X陀螺，输出取负
    mpu6050_data.pitch_g = -pitch.gyro_rate; // 俯仰角速度，供直立环 PID 的 D 项使用

    mpu6050_data.row   = -CF_Update(&row,   clean_ax, clean_az, mpu6050_data.gy);  // X加速度 + Y陀螺，输出取负
    mpu6050_data.row_g   = row.gyro_rate;  // 横滚角速度

    //Yaw 航向角积分（加入 ±0.15 °/s 死区，抑制静止温漂）
    if (mpu6050_data.gz > 0.15f || mpu6050_data.gz < -0.15f)
    {
        mpu6050_data.yaw += mpu6050_data.gz * 0.005f;
    }
}



