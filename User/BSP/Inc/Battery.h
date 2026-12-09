#ifndef __BATTERY_H
#define __BATTERY_H

#include "stm32f1xx_hal.h"

void    Battery_Init(void);
void    Battery_Update(void);
float   Battery_GetVoltage(void);
float   Battery_GetTemp(void);
uint8_t Battery_IsLow(void);

#endif /* __BATTERY_H */