@echo off
rem Abre el tracker: compila si hace falta, levanta el servidor y abre el navegador.
rem Cerrar con Ctrl+C o cerrando esta ventana.
cd /d "%~dp0tracker"
dotnet run -c Release -- serve --open
