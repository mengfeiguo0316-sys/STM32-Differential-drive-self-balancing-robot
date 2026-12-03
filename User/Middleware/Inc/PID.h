#ifndef __PID_H
#define __PID_H

#include "AT8236.h" 
#include "MPU6050.h"   
#include "encoder.h"

typedef struct {
    //机械中值与保护阈值
    float Mech_Zero;        

    // 直立环 PD 参数
    float Upright_Kp;
    float Upright_Kd;

    //  速度环 PI 参数
    float Velocity_Kp;
    float Velocity_Ki;
    float Velocity_Integral;// 速度环积分累加器
    float target_speed;

    //  转向环 PD 参数
    float Turn_Kp;
    float Turn_Kd;
    float target_turn;

    //  硬件死区与限幅 
    int   Motor_Deadzone;   
    int   PWM_Max;          
} Balance_PID_t;

extern Balance_PID_t Car_PID;

void Balance_PID_Init(void);
void PID_Control(MPU6050_Data_t* mpu6050_data, encoder_t* encoder_L, encoder_t* encoder_R);
#endif

