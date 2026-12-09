/************************************************
 * Developer : Gonk
 * GitHub    : https://github.com/mengfeiguo0316-sys
 * Email     : mengfeiguo0316@gmail.com or 2250513147@qq.com
 * Phone     : 199 5063 9665
 *
 * Version   : V1.0.0
 * Updated   : 2026-12-31
 *
 * Description:应用任务管理模块，负责系统主循环与业务任务调度主要管理软实时任务
 * 			   硬实时任务在中断完成保证系统稳定性。
 *   
 * Copyright (c) 2026 Gonk
 * All rights reserved.
 ************************************************/
#include "app_tasks.h"
#include "MPU6050.h"
#include "Filter.h"
#include "fast_math.h"
#include "Delay.h"
#include "VOFA+.h"
#include "Tasks.h"
#include "key.h"
#include "led.h"
#include "AT8236.h"
#include "Encoder.h"
#include "Buzzer.h"
#include "HC-SR04.h"
#include "Battery.h"
#include "PID.h"
#include "PID_Tuner.h"
#include "stm32f1xx_hal_def.h"
#include "stm32f1xx_hal_uart.h"
#include "uart_port.h"
#include "stm32f1xx_hal_tim.h"
#include "usart.h"
#include <stdint.h>


//函数声明
inline static void MPU6050_GetAngle(void);
volatile uint8_t g_motor_enabled=0;
volatile uint8_t mode = 0;

/************************************************ 应用任务初始化 ************************************************/
void app_Tasks_Init(void)
{
	Delay_Init();
    Filter_Init();
    Encoder_Init();
    Balance_PID_Init();
    MPU6050_Init();
    UART_Port_Init();//必须在 MX_USART3_UART_Init() 和 Balance_PID_Init() 之后调用
    PID_Tuner_Init(UART_Port_Write);
	Battery_Init();
    HC_SR04_Init();
    VOFA_Plus_Init();
}
/************************************************软实时任务 主循环轮询************************************************/
void app_task_LED1_TOGGLE(void)
{
	PERIODIC(LED1_TOGGLE, 500);
	BSP_LED_Toggle(LED1);
}

void app_task_Switch_Mode(void)
{
	//“状态变化触发”,主循环每次轮询，无需定时检测。
    if(BSP_KEY_Scan(KEY_ID_0) == KEY_SHORT)
	{
		mode++;
		mode = mode % 3;
	}
	//讲初始化放在按键扫描里，避免上电电机状态与按键状态冲突。
	if(BSP_KEY_Scan_Enable(KEY_ID_1)==KEY_Enable && g_motor_enabled==0)
	{
		g_motor_enabled=1;
		AT8236_Init();
	}
	else if(BSP_KEY_Scan_Enable(KEY_ID_1)==KEY_Disable && g_motor_enabled==1)
	{
		g_motor_enabled=0;
		AT8236_DeInit();
	}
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

void app_task_HC_SR04(void)
{
    PERIODIC(HC_SR04_Trig, 60);
    HC_SR04_Trig();
}

void app_task_Battery(void)
{
    PERIODIC(Battery,200);
	Battery_Update();
}

/************************************************测试调参任务 主循环轮询************************************************/
void app_task_test(void)
{
	PERIODIC(test ,500);
	//HAL_UART_Transmit(&huart1,(uint8_t *)s_adc_buf , 4, HAL_MAX_DELAY);
}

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

		if (!g_motor_enabled) //写在传感器后防止传感器饿死（失能期间完全不读 MPU，DATA_RDY 中断状态一直不清，INT 引脚可能不再产生新的上升沿）
		{
    		Car_PID.Velocity_Integral = 0.0f;   
    		return;                             
		}

		// 超声波测距模块测得的距离小于 10 cm/电池电压低于10V时，蜂鸣器报警，并且限制前进速度为 0,但是可以倒车。
        if(distance < 20.0f || Battery_GetVoltage() < 10.0f) 
        {
            BUZZER_ON();
            if(Car_PID.target_speed > 0.0f)
            Car_PID.target_speed = 0.0f; 
        }
        else if(distance>22.0f)
        {
            BUZZER_OFF();
        }
		
		switch(mode)
		{
			case 0://正常平地模式
			PID_Control(&mpu6050_data, &Encoder_L, &Encoder_R);
				break;
			case 1://爬坡模式

				break;
			case 2://超声波跟随模式  

				break;
			default:
				mode = 0;
				break;	
		}
        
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

    // Yaw 航向角积分（实车建议 ±1.0 °/s ~ ±1.5 °/s，兼顾防温漂与低速精度）
	if (mpu6050_data.gz > 1.0f || mpu6050_data.gz < -1.0f)
	{
    	mpu6050_data.yaw += mpu6050_data.gz * 0.005f;
	}
}





/**************************************************************************
Function: Check whether the car is picked up
Input   : Acceleration：Z-axis acceleration；Angle：The angle of balance；encoder_left：Left encoder count；encoder_right：Right encoder count
Output  : 1：picked up  0：No action
函数功能：检测小车是否被拿起
入口参数：Acceleration：z轴加速度；Angle：平衡的角度；encoder_left：左编码器计数；encoder_right：右编码器计数
返回  值：1:小车被拿起  0：小车未被拿起
**************************************************************************/
/*
int Pick_Up(float Acceleration,float Angle,int encoder_left,int encoder_right)
{ 		   
	 static u16 flag,count0,count1,count2;
	 if(flag==0)                                                      //第一步
	 {
			if(myabs(encoder_left)+myabs(encoder_right)<300)               //条件1，小车接近静止
			count0++;
			else 
			count0=0;		
			if(count0>10)				
			flag=1,count0=0; 
	 } 
	 if(flag==1)                                                      //进入第二步
	 {
			if(++count1>200)       count1=0,flag=0;                       //超时不再等待2000ms，返回第一步
			if(Acceleration>30000&&(Angle>(-20+Middle_angle))&&(Angle<(20+Middle_angle)))   //条件2，小车是在0度附近被拿起
				flag=2;			
	 } 
	  if(flag == 2)
	 {
		  if(++count2>100)       count2=0,flag=0;                    //超时不再等待1000ms
		  if(myabs(encoder_left+encoder_right)>3000)                   //条件3，小车的轮胎因为正反馈达到最大的转速
			{
				flag=0;
				return 1;                                                //检测到小车被拿起
			}
	 }		
	return 0;
}
*/
/**************************************************************************
Function: Check whether the car is lowered
Input   : The angle of balance；Left encoder count；Right encoder count
Output  : 1：put down  0：No action
函数功能：检测小车是否被放下
入口参数：平衡角度；左编码器读数；右编码器读数
返回  值：1：小车放下   0：小车未放下
**************************************************************************/
/*
int Put_Down(float Angle,int encoder_left,int encoder_right)
{ 		   
	 static u16 flag,count;	 
	 if(Pick_up_stop==0)                     //防止误检      
			return 0;	                 
	 if(flag==0)                                               
	 {
			if(Angle>(-10+Middle_angle)&&Angle<(10+Middle_angle)&&encoder_left==0&&encoder_right==0) //条件1，小车是在0度附近的
			flag=1; 
	 } 
	 if(flag==1)                                               
	 {
		  if(++count>50)                     //超时不再等待 500ms
		  {
				count=0;flag=0;
		  }
	    if(encoder_left>3&&encoder_right>3&&encoder_left<100&&encoder_right<100) //条件2，小车的轮胎在未上电的时候被人为转动  
			{ 
				flag=0;
				flag=0;
				return 1;                        //检测到小车被放下 
			}				                        
	 }
	return 0;
}
*/
