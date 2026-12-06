namespace BalanceCar.PidTuner.Core.Protocol;

/// <summary>
/// 固件实际上传的遥测：VOFA+.c:43-45 的 "%.1f,%.1f\r\n"，
/// 两个字段依次是 mpu6050_data.pitch（°）与 pitch_g（°/s），500 ms 一帧。
/// 量纲依据 app_tasks.c:109（三轴姿态角 单位：°、角速度 单位：°/s）与 PID.c:120。
/// </summary>
public readonly record struct TelemetrySample(double PitchDeg, double PitchRateDegPerSecond);
