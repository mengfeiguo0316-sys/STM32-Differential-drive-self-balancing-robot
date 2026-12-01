#ifndef __APP_TASKS_H
#define __APP_TASKS_H

#include "stm32f1xx_hal.h"
#include <stdint.h>


void app_Tasks_Init(void);
void app_task_VOFA_Plus(void);
void app_task_LED1_TOGGLE(void);
void app_task_Motor_Control(void);
void app_task_VOFA_Plus2(void);
void app_task_PID_Tuner(void);
#endif 

