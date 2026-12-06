@echo off
setlocal
cd /d "%~dp0"
set "EXE=src\BalanceCar.PidTuner.App\bin\Release\net8.0-windows10.0.19041.0\BalanceCar.PidTuner.exe"

if not exist "%EXE%" (
    echo [1/2] Building BalanceCar.PidTuner ...
    dotnet build BalanceCar.PidTuner.sln -c Release
    if errorlevel 1 (
        echo.
        echo Build failed. Check the messages above.
        pause
        exit /b 1
    )
)

echo [2/2] Starting BalanceCar.PidTuner ...
start "" "%EXE%"
