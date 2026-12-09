#ifndef __AT8236_H
#define __AT8236_H


void AT8236_Init(void);
void Motor_Brake(void);
void Motor_Set(int left, int right);
void AT8236_DeInit(void);
#endif