# Descarga Local

Aplicación para Windows que descarga audio y vídeo de enlaces de YouTube mediante yt-dlp y FFmpeg. La interfaz prioriza el flujo de audio y muestra el códec, el bitrate y una indicación de calidad de las pistas de origen cuando YouTube proporciona esos datos.

## Archivos

- `Abrir Descarga Local.exe`: aplicación ejecutable.
- `Extras/Para compartir - Descarga Local.zip`: paquete portátil con el ejecutable.
- `Extras/Guía de uso.txt`: instrucciones para usuarios.
- `Extras/Desarrollo/src/`: código fuente C# y XAML.
- `Extras/Desarrollo/Compilar.ps1`: script de compilación.

## Ejecutar

Usa Windows de 64 bits con .NET Framework 4.8 o 4.8.1. Abre `Abrir Descarga Local.exe`. La primera ejecución necesita conexión a Internet para preparar las herramientas de descarga; la aplicación las guarda dentro de `Extras/datos` junto a sus preferencias locales.

## Compilar

En Windows con .NET Framework 4.8 o 4.8.1 instalado, desde la raíz del proyecto ejecuta:

```powershell
.\Extras\Desarrollo\Compilar.ps1
```

El script compila el ejecutable y actualiza el ZIP portátil.

## Formatos de audio

El formato «Mejor audio» conserva la mejor pista que yt-dlp selecciona y usa WAV como alternativa cuando corresponde. También se puede elegir MP3 VBR de máxima calidad, M4A, WAV PCM u OGG Vorbis. El color de calidad se basa primero en la etiqueta de YouTube para cada pista y, si falta, en una estimación por códec y canales; una conversión no recupera información perdida en el audio de origen.

La disponibilidad de formatos y el funcionamiento de la extracción dependen de los datos que YouTube exponga en cada momento.
