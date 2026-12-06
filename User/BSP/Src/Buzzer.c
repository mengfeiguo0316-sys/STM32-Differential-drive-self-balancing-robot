/************************************************
 * Developer : Gonk
 * GitHub    : https://github.com/mengfeiguo0316-sys
 * Email     : mengfeiguo0316@gmail.com or 2250513147@qq.com
 * Phone     : 199 5063 9665
 *
 * Version   : V1.0.0
 * Updated   : 2026-12-6
 *
 * Description: 蜂鸣器驱动模块，负责蜂鸣器的初始化与控制
 *   
 * Copyright (c) 2026 Gonk
 * All rights reserved.
 ************************************************/
#include "Buzzer.h"



/*
  * @brief  函数功能：蜂鸣器报警
  * @param  count频率，0表示关闭报警
  */
void Buzzer_Alarm(uint16_t count)
{
    static uint16_t count_time = 0;
    if(0 == count)
    {
        BUZZER_OFF();
        count_time = 0;          // 顺便清零，避免下次启动时计数值残留
    }
    else if(++count_time >= count) //调用该函数的频率越高，count值越小，蜂鸣器的响声就越快
    {
        BUZZER_TOGGLE();
        count_time = 0;
    }
}