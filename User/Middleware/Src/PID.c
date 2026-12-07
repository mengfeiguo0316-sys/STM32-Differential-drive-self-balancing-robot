/************************************************
 * Developer : Gonk
 * GitHub    : https://github.com/mengfeiguo0316-sys
 * Email     : mengfeiguo0316@gmail.com or 2250513147@qq.com
 * Phone     : 199 5063 9665
 *
 * Version   : V1.0.0
 * Updated   : 2026-12-3
 *
 * Description:PID 控制器实现模块，提供位置式控制计算
 *   
 * Copyright (c) 2026 Gonk
 * All rights reserved.
 ************************************************/
#include "PID.h" 


#define SERIAL_PID   1//PID 模式控制器开关

Balance_PID_t Car_PID;

/*
 * @brief  初始化 位置式PID 控制器参数
 */
void Balance_PID_Init(void)
{
    // 已调节好的初始参数
    Car_PID.Upright_Kp        = 300.0f;
    Car_PID.Upright_Kd        = 15.0f;
    Car_PID.Mech_Zero         = 1.38f;   // 【机械中值】  

    Car_PID.Velocity_Kp       = 6.0f;
    Car_PID.Velocity_Ki       = 2.0f;
    Car_PID.Velocity_S_Kp = 0.023f;
    Car_PID.Velocity_S_Ki = 0.010f;
    Car_PID.target_speed      = 3.0f;
    Car_PID.Velocity_Integral = 0.0f;

    Car_PID.Turn_Kp           = 20.0f;
    Car_PID.Turn_Kd           = 12.0f;
    Car_PID.Bluetooth_Control = 1;//蓝牙模式
    Car_PID.target_turn       = 0.0f;//转向油门
    Car_PID.target_yaw        = 0.0f;//定点旋转模式

    Car_PID.PWM_Max           = 3599;
}

#if SERIAL_PID
/**
* @brief  （转向环+速度环+直立环）串级PID控制器
* @param  mpu6050_data: MPU6050 数据结构体指针
* @param  encoder_L: 左轮编码器数据结构体指针
* @param  encoder_R: 右轮编码器数据结构体指针
*/
void PID_Control(MPU6050_Data_t* mpu6050_data, encoder_t* encoder_L, encoder_t* encoder_R)
{
    //倾倒硬保护:角度偏离平衡点超过 45° 说明已倒地，立刻断电保护电机
    if (mpu6050_data->pitch - Car_PID.Mech_Zero> 45.0f || mpu6050_data->pitch - Car_PID.Mech_Zero< -45.0f)
    {
        Car_PID.Velocity_Integral = 0.0f;//防止倒地或拎起后积分残留，一落地直接飞车
        Motor_Set(0, 0);
        return;
    }

    /********** 速度环 PI 调节 **********/

    //计算小车平均速度
    float current_speed = (encoder_L->velocity_filter + encoder_R->velocity_filter) * 0.5f;

    //计算速度误差
    float err = Car_PID.target_speed - current_speed;

    //积分累加 + 防饱和限幅（防止拎起小车时积分爆表）
    Car_PID.Velocity_Integral += err * 0.005f;// 5ms 积分累加
    if (Car_PID.Velocity_Integral >  1000.0f) Car_PID.Velocity_Integral =  1000.0f;//速度为mm/s，这里表示最大积分1m距离回到原位，超出就回不来。
    if (Car_PID.Velocity_Integral < -1000.0f) Car_PID.Velocity_Integral = -1000.0f;//推一下小车看是否能回到原点，一直来回摆动考虑减小ki与最大积分值，回的很慢差的很多加大ki与最大积分值。

    // 计算目标倾角偏移量（前倾为正，后仰为负）
    float target_angle = Car_PID.Velocity_S_Kp * err+ Car_PID.Velocity_S_Ki * Car_PID.Velocity_Integral;

    // 【串级核心保护】限制最大允许倾角 ±12°，绝不让速度环把车顶翻
    if (target_angle >  12.0f) target_angle =  12.0f;
    if (target_angle < -12.0f) target_angle = -12.0f;

    /********** 直立环 PD 调节 **********/

    //计算角度偏差
    float bias = mpu6050_data->pitch - (Car_PID.Mech_Zero+target_angle);// 目标倾角 = 机械中值 + 速度环计算出的目标倾角偏移量

    //位置式 PD 核心计算:P 项负责扶正，D 项负责阻尼防震荡
    float pwm1 = Car_PID.Upright_Kp * bias + Car_PID.Upright_Kd * mpu6050_data->pitch_g;

    /********** 转向环 PD 调节 **********/
    float pwm_turn=0;
    if(Car_PID.Bluetooth_Control)
    {
        // target_turn 为转向油门（0=直行/原地锁头，正/负=左右转）
        pwm_turn=Car_PID.Turn_Kp*Car_PID.target_turn + Car_PID.Turn_Kd*mpu6050_data->gz;
    }
    else
    {
        //定点旋转（yaw会漂移，短期很准。需要九轴磁力计来修正）
        float yaw_err = mpu6050_data->yaw - Car_PID.target_yaw;
        pwm_turn=Car_PID.Turn_Kp*yaw_err + Car_PID.Turn_Kd*mpu6050_data->gz;
    }

    // 限制转向环最大权限，永远给直立环留足保命余量
    if (pwm_turn >  800.0f) pwm_turn =  800.0f;
    if (pwm_turn < -800.0f) pwm_turn = -800.0f;

    /********** 差速叠加 **********/
    int pwm_l= (int)(pwm1 + pwm_turn);//只截断一次小数精度，最大限度保留原始精度。
    int pwm_r= (int)(pwm1 - pwm_turn);

    //PWM 限幅
    if (pwm_l >  Car_PID.PWM_Max) pwm_l =  Car_PID.PWM_Max;
    if (pwm_l < -Car_PID.PWM_Max) pwm_l = -Car_PID.PWM_Max;
    if (pwm_r >  Car_PID.PWM_Max) pwm_r =  Car_PID.PWM_Max;
    if (pwm_r < -Car_PID.PWM_Max) pwm_r = -Car_PID.PWM_Max;

    Motor_Set(pwm_l, -pwm_r);
}
#else
/**
* @brief  转向环+速度环+直立环控制并联PID控制，所有速度，角度均经过滤波处理的干净数据。
* @param  mpu6050_data: MPU6050 数据结构体指针
* @param  encoder_L: 左轮编码器数据结构体指针
* @param  encoder_R: 右轮编码器数据结构体指针
 */
void PID_Control(MPU6050_Data_t* mpu6050_data, encoder_t* encoder_L, encoder_t* encoder_R)
{
    //倾倒硬保护:角度偏离平衡点超过 45° 说明已倒地，立刻断电保护电机
    if (mpu6050_data->pitch - Car_PID.Mech_Zero> 45.0f || mpu6050_data->pitch - Car_PID.Mech_Zero< -45.0f)
    {
        Car_PID.Velocity_Integral = 0.0f;// 【必须补上这句！】防止倒地或拎起后积分残留，一落地直接飞车
        Motor_Set(0, 0);
        return;
    }

    /********** 直立环 PD 调节 **********/

    //计算角度偏差
    float bias = mpu6050_data->pitch - Car_PID.Mech_Zero;

    //位置式 PD 核心计算:P 项负责扶正，D 项负责阻尼防震荡
    float pwm1 = Car_PID.Upright_Kp * bias + Car_PID.Upright_Kd * mpu6050_data->pitch_g;

    /********** 速度环 PI 调节 **********/

    //计算俩轮平均速度
    float current_speed = (encoder_L->velocity_filter + encoder_R->velocity_filter) * 0.5f;

    //计算误差
    float err = current_speed - Car_PID.target_speed;

    //积分累加 + 防饱和限幅（防止拎起小车时积分爆表）
    Car_PID.Velocity_Integral += err * 0.005f;// 5ms 积分累加

    if (Car_PID.Velocity_Integral >  1000.0f) Car_PID.Velocity_Integral =  1000.0f;//速度为mm/s，这里表示最大积分1m距离回到原位，超出就回不来。
    if (Car_PID.Velocity_Integral < -1000.0f) Car_PID.Velocity_Integral = -1000.0f;//推一下小车看是否能回到原点，一直来回摆动考虑减小ki与最大积分值，回的很慢差的很多加大ki与最大积分值。

    float pwm2 = Car_PID.Velocity_Kp * err + Car_PID.Velocity_Ki * Car_PID.Velocity_Integral;//推一下小车看是否能快速停下否则加大kp

    /********** 转向环 PD 调节 **********/
    float pwm_turn=0;
    if(Car_PID.Bluetooth_Control)
    {
        // target_turn 为转向油门（0=直行/原地锁头，正/负=左右转）
        pwm_turn=Car_PID.Turn_Kp*Car_PID.target_turn + Car_PID.Turn_Kd*mpu6050_data->gz;
    }
    else
    {
        //定点旋转（yaw会漂移，短期很准。需要九轴磁力计来修正）
        float yaw_err = mpu6050_data->yaw - Car_PID.target_yaw;
        pwm_turn=Car_PID.Turn_Kp*yaw_err + Car_PID.Turn_Kd*mpu6050_data->gz;
    }
        
    // 限制转向环最大权限，永远给直立环留足保命余量
    if (pwm_turn >  800.0f) pwm_turn =  800.0f;
    if (pwm_turn < -800.0f) pwm_turn = -800.0f;
    
    /********** 并联相加 **********/
    int pwm_l= (int)(pwm1 + pwm2 + pwm_turn);//只截断一次小数精度，最大限度保留原始精度。
    int pwm_r= (int)(pwm1 + pwm2 - pwm_turn);

    //PWM 限幅
    if (pwm_l >  Car_PID.PWM_Max) pwm_l =  Car_PID.PWM_Max;
    if (pwm_l < -Car_PID.PWM_Max) pwm_l = -Car_PID.PWM_Max;
    if (pwm_r >  Car_PID.PWM_Max) pwm_r =  Car_PID.PWM_Max;
    if (pwm_r < -Car_PID.PWM_Max) pwm_r = -Car_PID.PWM_Max;

    Motor_Set(pwm_l, -pwm_r);
}
# endif
//AT8236低速时速度线性本来就好所以不需要加入死区补偿，更何况KP值本来就很大低速时0.5度就能给到150的pwm值加上160的死区补偿就会导致小车速度在平衡点来回暴力阶跃冲击。
//去除死区：相当于连续的线性斜坡代替了生硬的死区台阶


static void Speed_slope_compensation(void)
{
    // 速度环斜坡补偿，低速时增加斜坡补偿，防止小车在低速时无法克服摩擦力而停滞
    if (Car_PID.target_speed > 0.0f && Car_PID.target_speed < 50.0f)
    {
        Car_PID.Velocity_S_Kp = 0.030f;
        Car_PID.Velocity_S_Ki = 0.015f;
    }
    else if (Car_PID.target_speed < 0.0f && Car_PID.target_speed > -50.0f)
    {
        Car_PID.Velocity_S_Kp = 0.030f;
        Car_PID.Velocity_S_Ki = 0.015f;
    }
    else
    {
        Car_PID.Velocity_S_Kp = 0.023f;
        Car_PID.Velocity_S_Ki = 0.010f;
    }
}

