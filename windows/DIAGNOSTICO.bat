@echo off
setlocal
chcp 65001 >nul
set "B=%LOCALAPPDATA%\Onda\bin"
set "OUT=%USERPROFILE%\Desktop\onda_diagnostico.txt"
set "PATH=%B%;%PATH%"
echo === Onda - diagnostico === > "%OUT%"
echo.>> "%OUT%"
echo --- Pasta de componentes --- >> "%OUT%"
dir "%B%" >> "%OUT%" 2>&1
echo.>> "%OUT%"
echo --- Versoes --- >> "%OUT%"
"%B%\yt-dlp.exe" --version >> "%OUT%" 2>&1
"%B%\deno.exe" --version >> "%OUT%" 2>&1
"%B%\ffmpeg.exe" -version 2>&1 | findstr /b "ffmpeg version" >> "%OUT%"
echo.>> "%OUT%"
echo --- Teste de download de audio (mesmo comando do app) --- >> "%OUT%"
del "%TEMP%\onda_teste.m4a" >nul 2>nul
"%B%\yt-dlp.exe" --ignore-config -v -f "bestaudio[ext=m4a]" --no-playlist --ffmpeg-location "%B%\ffmpeg.exe" -o "%TEMP%\onda_teste.%%(ext)s" -- "https://www.youtube.com/watch?v=dQw4w9WgXcQ" >> "%OUT%" 2>&1
if exist "%TEMP%\onda_teste.m4a" (echo RESULTADO: arquivo baixado com sucesso >> "%OUT%") else (echo RESULTADO: NAO baixou >> "%OUT%")
echo.>> "%OUT%"
echo --- Ultimas linhas do log do app --- >> "%OUT%"
powershell -NoProfile -Command "if (Test-Path '%LOCALAPPDATA%\Onda\logs\onda.log') { Get-Content '%LOCALAPPDATA%\Onda\logs\onda.log' -Tail 40 } else { 'sem log' }" >> "%OUT%" 2>&1
echo.
echo Pronto. Abra o arquivo onda_diagnostico.txt na sua Area de Trabalho e me envie o conteudo.
pause
