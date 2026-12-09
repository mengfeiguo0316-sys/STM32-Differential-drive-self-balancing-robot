#ifndef __KEY_H
#define __KEY_H

#include <stdint.h>

typedef enum {
    KEY_ID_0 = 0,
    KEY_ID_1 = 1,
    KEY_ID_NUM
} key_id_t;

typedef enum {
    KEY_NONE = 0,
    KEY_SHORT,
    KEY_LONG,
    KEY_Enable,
    KEY_Disable
} key_state_t;

key_state_t BSP_KEY_Scan(key_id_t id); 
key_state_t BSP_KEY_Scan_Enable(key_id_t id);
#endif