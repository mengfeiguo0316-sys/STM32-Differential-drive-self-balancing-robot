/************************************************
 * Developer : Gonk
 * GitHub    : https://github.com/mengfeiguo0316-sys
 * Email     : mengfeiguo0316@gmail.com or 2250513147@qq.com
 * Phone     : 199 5063 9665
 *
 * Version   : V1.0.0
 * Updated   : 2026-11-30
 *
 * Description:PID 控制器实现模块，提供位置式控制计算
 *   
 * Copyright (c) 2026 Gonk
 * All rights reserved.
 ************************************************/
#include "PID.h"
#include "AT8236.h" 

Balance_PID_t Car_PID;

void Balance_PID_Init(void)
{

    Car_PID.Mech_Zero         = 1.38f;   // 【机械中值】

    // 初始调试参数全部清零，逐环填入
    Car_PID.Upright_Kp        = 300.0f;
    Car_PID.Upright_Kd        = 15.0f;

    Car_PID.Velocity_Kp       = 0.0f;
    Car_PID.Velocity_Ki       = 0.0f;
    Car_PID.Velocity_Integral = 0.0f;

    Car_PID.Turn_Kp           = 0.0f;
    Car_PID.Turn_Kd           = 0.0f;

    Car_PID.Motor_Deadzone    = 0.0;     
    Car_PID.PWM_Max           = 3599;
}


/**
 * @brief  纯直立环 PD 控制（在 5ms 外部中断中，Get_Angle() 之后调用）
 * @param  pitch   : 当前融合后的俯仰角 (deg)
 * @param  pitch_g : 当前俯仰角速度 (deg/s，已与 pitch 同向)
 */
void Upright_Control_5ms(float pitch, float pitch_g)
{
    //倾倒硬保护:角度偏离平衡点超过 45° 说明已倒地，立刻断电保护电机
    if (pitch - Car_PID.Mech_Zero> 45.0f || pitch - Car_PID.Mech_Zero< -45.0f)
    {
        Motor_Set(0, 0);
        return;
    }

    //计算角度偏差
    float bias = pitch - Car_PID.Mech_Zero;

    //位置式 PD 核心计算:P 项负责扶正，D 项负责阻尼防震荡
    int pwm = (int)(Car_PID.Upright_Kp * bias + Car_PID.Upright_Kd * pitch_g);

    //死区补偿
    //if (pwm > 0)      pwm +=Car_PID.Motor_Deadzone;
    //else if (pwm < 0) pwm -=Car_PID.Motor_Deadzone;
    
    //死区缓冲写法避免过零硬跳变导致电机高频震动 
    if (pwm> 15)       pwm += Car_PID.Motor_Deadzone;
    else if (pwm< -15) pwm -= Car_PID.Motor_Deadzone;

    //PWM 限幅
    if (pwm >  Car_PID.PWM_Max) pwm =  Car_PID.PWM_Max;
    if (pwm < -Car_PID.PWM_Max) pwm = -Car_PID.PWM_Max;

    //输出
    Motor_Set(pwm, -pwm);
}


