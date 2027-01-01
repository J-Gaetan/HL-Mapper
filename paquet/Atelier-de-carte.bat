@echo off
chcp 65001 >nul
cd /d "%~dp0"
dotnet --list-runtimes 2>nul | findstr /c:"Microsoft.NETCore.App 10." >nul
if errorlevel 1 (
  echo Il manque .NET 10 Runtime, version Windows x64.
  echo Telecharge-le ici, puis relance ce fichier :
  echo https://dotnet.microsoft.com/download/dotnet/10.0
  pause
  exit /b 1
)
rem Une mise a jour deposee pendant que l'Atelier etait ouvert s'installe ici.
if exist "programme\AtelierDeCarte-nouveau.dll" move /y "programme\AtelierDeCarte-nouveau.dll" "programme\AtelierDeCarte.dll" >nul 2>nul
dotnet "%~dp0programme\AtelierDeCarte.dll" %*
if errorlevel 1 if "%~1"=="" pause
