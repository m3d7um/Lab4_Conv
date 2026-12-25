@echo off
cd /d "%~dp0"
dotnet run --project CurrencyConverter.Api\CurrencyConverter.Api.csproj
pause
