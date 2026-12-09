/* USER CODE BEGIN Header */
/**
  ******************************************************************************
  * @file           : main.h
  * @brief          : Header for main.c file.
  *                   This file contains the common defines of the application.
  ******************************************************************************
  * @attention
  *
  * Copyright (c) 2026 STMicroelectronics.
  * All rights reserved.
  *
  * This software is licensed under terms that can be found in the LICENSE file
  * in the root directory of this software component.
  * If no LICENSE file comes with this software, it is provided AS-IS.
  *
  ******************************************************************************
  */
/* USER CODE END Header */

/* Define to prevent recursive inclusion -------------------------------------*/
#ifndef __MAIN_H
#define __MAIN_H

#ifdef __cplusplus
extern "C" {
#endif

/* Includes ------------------------------------------------------------------*/
#include "stm32f1xx_hal.h"

/* Private includes ----------------------------------------------------------*/
/* USER CODE BEGIN Includes */

/* USER CODE END Includes */

/* Exported types ------------------------------------------------------------*/
/* USER CODE BEGIN ET */

/* USER CODE END ET */

/* Exported constants --------------------------------------------------------*/
/* USER CODE BEGIN EC */

/* USER CODE END EC */

/* Exported macro ------------------------------------------------------------*/
/* USER CODE BEGIN EM */

/* USER CODE END EM */

/* Exported functions prototypes ---------------------------------------------*/
void Error_Handler(void);

/* USER CODE BEGIN EFP */

/* USER CODE END EFP */

/* Private defines -----------------------------------------------------------*/
#define Enable_Pin GPIO_PIN_13
#define Enable_GPIO_Port GPIOC
#define Trig_Pin GPIO_PIN_15
#define Trig_GPIO_Port GPIOC
#define Battery_Pin GPIO_PIN_1
#define Battery_GPIO_Port GPIOC
#define LED1_Pin GPIO_PIN_2
#define LED1_GPIO_Port GPIOC
#define LED2_Pin GPIO_PIN_3
#define LED2_GPIO_Port GPIOC
#define key_Pin GPIO_PIN_0
#define key_GPIO_Port GPIOA
#define Capture_Pin GPIO_PIN_1
#define Capture_GPIO_Port GPIOA
#define LIN1_Pin GPIO_PIN_6
#define LIN1_GPIO_Port GPIOA
#define LIN2_Pin GPIO_PIN_7
#define LIN2_GPIO_Port GPIOA
#define RIN1_Pin GPIO_PIN_0
#define RIN1_GPIO_Port GPIOB
#define RIN2_Pin GPIO_PIN_1
#define RIN2_GPIO_Port GPIOB
#define SCL_Pin GPIO_PIN_14
#define SCL_GPIO_Port GPIOB
#define SDA_Pin GPIO_PIN_15
#define SDA_GPIO_Port GPIOB
#define R_Encoder1_Pin GPIO_PIN_6
#define R_Encoder1_GPIO_Port GPIOC
#define R_Encoder2_Pin GPIO_PIN_7
#define R_Encoder2_GPIO_Port GPIOC
#define Buzzer_Pin GPIO_PIN_15
#define Buzzer_GPIO_Port GPIOA
#define L_Encoder1_Pin GPIO_PIN_6
#define L_Encoder1_GPIO_Port GPIOB
#define L_Encoder2_Pin GPIO_PIN_7
#define L_Encoder2_GPIO_Port GPIOB
#define INT_Pin GPIO_PIN_9
#define INT_GPIO_Port GPIOB
#define INT_EXTI_IRQn EXTI9_5_IRQn

/* USER CODE BEGIN Private defines */

/* USER CODE END Private defines */

#ifdef __cplusplus
}
#endif

#endif /* __MAIN_H */
