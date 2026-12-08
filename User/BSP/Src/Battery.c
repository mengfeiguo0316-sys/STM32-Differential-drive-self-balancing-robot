#include "Battery.h"


  HAL_ADCEx_Calibration_Start(&hadc1);
  HAL_ADC_Start(&hadc1);
  HAL_ADC_PollForConversion(&hadc1, HAL_MAX_DELAY);
  uint16_t adc_value;
  float battery_voltage = 0.0f;
  char message[40]="";


    adc_value = HAL_ADC_GetValue(&hadc1);
    battery_voltage = (float)adc_value / 4096.0f* 3.3f; 
    sprintf(message, "Voltage: %d %.2f V\r\n",adc_value, battery_voltage);
    HAL_UART_Transmit(&huart1, (uint8_t*)message, strlen(message), HAL_MAX_DELAY);
    HAL_Delay(500);
