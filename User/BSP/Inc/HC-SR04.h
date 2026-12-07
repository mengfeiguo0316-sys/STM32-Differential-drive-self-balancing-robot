#ifndef __HC_SR04_H
#define __HC_SR04_H


void HC_SR04_Init(void);
void HC_SR04_Trig(void);

extern volatile float distance;    

#endif