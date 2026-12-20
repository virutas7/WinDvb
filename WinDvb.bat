@echo off
setlocal
set "DIR=%~dp0"
set "JAR=%DIR%build\libs\WinDvb-1.0.0-all.jar"
if not exist "%JAR%" set "JAR=%DIR%WinDvb-1.0.0-all.jar"
if not exist "%JAR%" (
    echo [WinDvb] JAR not found. Building WinDvb first...
    call "%DIR%gradlew.bat" fatJar --no-daemon
)
where java >nul 2>&1
if %errorlevel%==0 (
    java -jar "%JAR%" %*
) else if exist "%LOCALAPPDATA%\Programs\jdk-17\jdk-17.0.21.1+2\bin\java.exe" (
    "%LOCALAPPDATA%\Programs\jdk-17\jdk-17.0.21.1+2\bin\java.exe" -jar "%JAR%" %*
) else (
    echo [WinDvb] Java 17+ is required. Run install.ps1 or install Adoptium Temurin 17.
    pause
)
