/************************************************
 * Developer : claude
 * Version   : V2.1.0
 * Updated   : 2026-12-01
 *
 * Description:PID 参数整定协议实现
 *             直接读写 PID.c 中的 Car_PID，不使用任何自定义结构体。
 *             模块状态全部为文件内 static 变量。
 *
 * 命令（ASCII，行尾 '\r' 或 '\n'）：
 *   u_kp=220,u_kd=2.5      单行 1~5 个赋值，逗号分隔
 *   get                    查询当前参数
 *   default                恢复 PID.c 中的默认值（调用 Balance_PID_Init）
 *
 * 成功回复 "ok"，失败回复 "err"。
 ************************************************/
#include "PID_Tuner.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "PID.h"

#define PID_TUNER_LINE_MAX   96U
#define PID_TUNER_REPLY_MAX  256U
#define PID_TUNER_MAX_ITEMS  5U

/* 模块内部状态 */
static char              s_line[PID_TUNER_LINE_MAX];
static uint16_t          s_line_len;
static uint8_t           s_line_overflow;
static PID_Tuner_WriteFn s_write;

/* ====================== 内部工具 ====================== */

static void ReplyText(const char *text)
{
    if ((s_write != NULL) && (text != NULL))
    {
        s_write((const uint8_t *)text, (uint16_t)strlen(text));
    }
}

static char *TrimSpaces(char *text)
{
    char *end;

    while ((*text == ' ') || (*text == '\t'))
    {
        text++;
    }

    end = text + strlen(text);
    while ((end > text) && ((end[-1] == ' ') || (end[-1] == '\t')))
    {
        end--;
        *end = '\0';
    }

    return text;
}

static uint8_t ParseFloat(const char *text, float *value)
{
    char *end = NULL;
    float parsed = strtof(text, &end);

    if ((end == text) || (end == NULL) || (*end != '\0'))
    {
        return 0U;
    }

    *value = parsed;
    return 1U;
}

static uint8_t InRange(float value, float min, float max)
{
    return (uint8_t)((value >= min) && (value <= max));
}

/*
 * 处理一个赋值项 key=value。
 * apply = 0：只校验，不写 Car_PID；
 * apply = 1：校验通过后真正写入。
 * 先对整行做一次 apply = 0 的校验，可以避免一行中有非法项时
 * 前面的参数已经被改掉一半。
 *
 * 参数名与 Car_PID 字段的对应关系全部集中在这里。
 * 注意：Balance_PID_t 的速度环只有 Kp/Ki（PI 控制），
 *       没有 Velocity_Kd，所以暂不支持 v_kd。
 */
static uint8_t ApplyAssignment(const char *key, const char *text, uint8_t apply)
{
    float value;

    if (ParseFloat(text, &value) == 0U)
    {
        return 0U;
    }

    if (strcmp(key, "u_kp") == 0)
    {
        if (InRange(value, -10000.0f, 10000.0f) == 0U) return 0U;
        if (apply != 0U) Car_PID.Upright_Kp = value;
    }
    else if (strcmp(key, "u_kd") == 0)
    {
        if (InRange(value, -10000.0f, 10000.0f) == 0U) return 0U;
        if (apply != 0U) Car_PID.Upright_Kd = value;
    }
    else if (strcmp(key, "zero") == 0)
    {
        if (InRange(value, -90.0f, 90.0f) == 0U) return 0U;
        if (apply != 0U) Car_PID.Mech_Zero = value;
    }
    else if (strcmp(key, "v_kp") == 0)
    {
        if (InRange(value, -10000.0f, 10000.0f) == 0U) return 0U;
        if (apply != 0U) Car_PID.Velocity_Kp = value;
    }
    else if (strcmp(key, "v_ki") == 0)
    {
        if (InRange(value, -10000.0f, 10000.0f) == 0U) return 0U;
        if (apply != 0U) Car_PID.Velocity_Ki = value;
    }
    else if (strcmp(key, "v_s_kp") == 0)
    {
        if (InRange(value, -10.0f, 10.0f) == 0U) return 0U;       /* 串级速度环→目标倾角 */
        if (apply != 0U) Car_PID.Velocity_S_Kp = value;
    }
    else if (strcmp(key, "v_s_ki") == 0)
    {
        if (InRange(value, -10.0f, 10.0f) == 0U) return 0U;       /* 串级速度环→目标倾角 */
        if (apply != 0U) Car_PID.Velocity_S_Ki = value;
    }
    else if (strcmp(key, "v_speed") == 0)
    {
        if (InRange(value, -1000.0f, 1000.0f) == 0U) return 0U;   /* mm/s */
        if (apply != 0U) Car_PID.target_speed = value;
    }
    else if (strcmp(key, "t_kp") == 0)
    {
        if (InRange(value, -10000.0f, 10000.0f) == 0U) return 0U;
        if (apply != 0U) Car_PID.Turn_Kp = value;
    }
    else if (strcmp(key, "t_kd") == 0)
    {
        if (InRange(value, -10000.0f, 10000.0f) == 0U) return 0U;
        if (apply != 0U) Car_PID.Turn_Kd = value;
    }
    else if (strcmp(key, "t_turn") == 0)
    {
        if (InRange(value, -180.0f, 180.0f) == 0U) return 0U;     /* 转向油门 */
        if (apply != 0U) Car_PID.target_turn = value;
    }
    else if (strcmp(key, "t_yaw") == 0)
    {
        if (InRange(value, -360.0f, 360.0f) == 0U) return 0U;     /* 目标航向角 deg */
        if (apply != 0U) Car_PID.target_yaw = value;
    }
    else if (strcmp(key, "bt") == 0)
    {
        /* 0 = 定点旋转（t_yaw 生效），1 = 蓝牙转向（t_turn 生效） */
        if ((value != 0.0f) && (value != 1.0f)) return 0U;
        if (apply != 0U) Car_PID.Bluetooth_Control = (uint8_t)value;
    }
    else
    {
        return 0U;      /* 未知参数名 */
    }

    return 1U;
}

/*
 * 解析 “key=value[,key=value]...” 形式的整行内容。
 * 会原地把 '=' 和 ',' 改成 '\0'，因此调用前需为校验准备一份副本。
 * 返回值：1 = 全部合法（apply=1 时已写入），0 = 有错误。
 */
static uint8_t ParseAssignments(char *line, uint8_t apply)
{
    uint8_t count = 0U;
    char *cursor = line;

    while (*cursor != '\0')
    {
        char *comma = strchr(cursor, ',');
        char *equal = strchr(cursor, '=');
        char *key;
        char *value;

        /* 当前项必须含 '='，且 '=' 不能在分隔逗号之后 */
        if ((equal == NULL) || ((comma != NULL) && (comma < equal)))
        {
            return 0U;
        }

        *equal = '\0';
        if (comma != NULL)
        {
            *comma = '\0';
        }

        key = TrimSpaces(cursor);
        value = TrimSpaces(equal + 1);

        if ((key[0] == '\0') || (value[0] == '\0'))
        {
            return 0U;
        }

        count++;
        if (count > PID_TUNER_MAX_ITEMS)
        {
            return 0U;      /* 单行最多 5 个赋值 */
        }

        if (ApplyAssignment(key, value, apply) == 0U)
        {
            return 0U;
        }

        if (comma == NULL)
        {
            break;
        }

        cursor = comma + 1;
    }

    return (uint8_t)(count > 0U);
}

static void ReplyGet(void)
{
    char buffer[PID_TUNER_REPLY_MAX];
    int len;

    len = snprintf(buffer, sizeof(buffer),
                   "u_kp=%.3f,u_kd=%.3f,zero=%.3f,"
                   "v_kp=%.3f,v_ki=%.3f,v_s_kp=%.3f,v_s_ki=%.3f,v_speed=%.3f,"
                   "t_kp=%.3f,t_kd=%.3f,t_turn=%.3f,t_yaw=%.3f,bt=%d\r\n",
                   (double)Car_PID.Upright_Kp,
                   (double)Car_PID.Upright_Kd,
                   (double)Car_PID.Mech_Zero,
                   (double)Car_PID.Velocity_Kp,
                   (double)Car_PID.Velocity_Ki,
                   (double)Car_PID.Velocity_S_Kp,
                   (double)Car_PID.Velocity_S_Ki,
                   (double)Car_PID.target_speed,
                   (double)Car_PID.Turn_Kp,
                   (double)Car_PID.Turn_Kd,
                   (double)Car_PID.target_turn,
                   (double)Car_PID.target_yaw,
                   (int)Car_PID.Bluetooth_Control);

    if (len > 0)
    {
        if (len >= (int)sizeof(buffer))
        {
            len = (int)sizeof(buffer) - 1;
        }
        s_write((const uint8_t *)buffer, (uint16_t)len);
    }
}

static void ProcessLine(void)
{
    char check[PID_TUNER_LINE_MAX];
    char *command;
    size_t length;

    if (s_line_len == 0U)
    {
        return;
    }

    s_line[s_line_len] = '\0';
    command = TrimSpaces(s_line);

    if (strcmp(command, "get") == 0)
    {
        ReplyGet();
        return;
    }

    if (strcmp(command, "default") == 0)
    {
        Balance_PID_Init();
        ReplyText("ok\r\n");
        return;
    }

    length = strlen(s_line);
    if (length >= sizeof(check))
    {
        ReplyText("err\r\n");
        return;
    }
    memcpy(check, s_line, length + 1U);

    /* 先整行校验，全部合法后再统一写入 */
    if ((ParseAssignments(check, 0U) == 0U) ||
        (ParseAssignments(s_line, 1U) == 0U))
    {
        ReplyText("err\r\n");
        return;
    }

    ReplyText("ok\r\n");
}

static void FeedByte(uint8_t byte)
{
    /* 行尾：'\r'、'\n'、'\r\n' 均可 */
    if ((byte == '\r') || (byte == '\n'))
    {
        if (s_line_overflow != 0U)
        {
            s_line_overflow = 0U;
            s_line_len = 0U;
            return;
        }

        if (s_line_len > 0U)
        {
            ProcessLine();
            s_line_len = 0U;
        }
        return;
    }

    /* 制表符当空格，其他控制字符/非 ASCII 字符忽略 */
    if (byte == '\t')
    {
        byte = ' ';
    }
    else if ((byte < 0x20U) || (byte > 0x7EU))
    {
        return;
    }

    if (s_line_overflow != 0U)
    {
        return;
    }

    if (s_line_len >= (PID_TUNER_LINE_MAX - 1U))
    {
        s_line_overflow = 1U;
        s_line_len = 0U;
        ReplyText("err\r\n");
        return;
    }

    s_line[s_line_len] = (char)byte;
    s_line_len++;
}

/* ====================== 对外接口 ====================== */

void PID_Tuner_Init(PID_Tuner_WriteFn write)
{
    s_write = write;
    s_line_len = 0U;
    s_line_overflow = 0U;
    s_line[0] = '\0';
}

void PID_Tuner_Feed(const uint8_t *data, uint16_t len)
{
    uint16_t i;

    if ((s_write == NULL) || (data == NULL))
    {
        return;
    }

    for (i = 0U; i < len; i++)
    {
        FeedByte(data[i]);
    }
}
