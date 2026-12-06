#ifndef __BUZZER_H
#define __BUZZER_H

#include "stm32f1xx_hal.h"

//原函数带参数，宏定义必须加括号。表示它是一个函数宏
#define BUZZER_ON()     HAL_GPIO_WritePin(GPIOA, GPIO_PIN_15, GPIO_PIN_SET)
#define BUZZER_OFF()    HAL_GPIO_WritePin(GPIOA, GPIO_PIN_15, GPIO_PIN_RESET)
#define BUZZER_TOGGLE() HAL_GPIO_TogglePin(GPIOA, GPIO_PIN_15)

void Buzzer_Alarm(uint16_t count);
#endif
