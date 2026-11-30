@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo Instale o .NET 8 SDK: winget install -e --id Microsoft.DotNet.SDK.8
  pause & exit /b 1
)
echo Compilando o Onda (Release)...
dotnet publish Onda.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "%~dp0dist"
if errorlevel 1 (
  echo.
  echo A compilacao falhou. Copie as linhas "error" acima e me envie.
  pause & exit /b 1
)
echo.
echo Pronto: %~dp0dist\Onda.exe
start "" "%~dp0dist\Onda.exe"
endlocal

