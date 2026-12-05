# Emilio Reato Y2Mate

Descargador portátil para Windows que descarga audio y vídeo de enlaces de YouTube mediante yt-dlp y FFmpeg. La aplicación se llama «Descarga Local» dentro de Windows; este repositorio se publica como Emilio Reato Y2Mate.

## Archivos

- `Abrir Descarga Local.exe`: aplicación ejecutable.
- `Extras/Para compartir - Descarga Local.zip`: paquete portátil con el ejecutable.
- `Extras/Guía de uso.txt`: instrucciones para usuarios.
- `Extras/Desarrollo/src/`: código fuente C# y XAML.
- `Extras/Desarrollo/Compilar.ps1`: script de compilación.

## Ejecutar

Usa Windows de 64 bits con .NET Framework 4.8 o 4.8.1. No hace falta compilar ni instalar yt-dlp, Deno o FFmpeg por separado. Abre `Abrir Descarga Local.exe`; la aplicación prepara las herramientas de descarga la primera vez que hacen falta y las guarda en `Extras/datos`. Para esa preparación y para descargar, necesita conexión a Internet.

## Clonar y ejecutar

En el otro ordenador, autentícate en GitHub con acceso a este repositorio y ejecuta:

```powershell
git clone https://github.com/emilioreato/Emilio-Reato-Y2Mate.git
cd Emilio-Reato-Y2Mate
.\Abrir Descarga Local.exe
```

El repositorio incluye el código fuente, el ejecutable listo para abrir, la guía y el ZIP portátil. Las preferencias y herramientas descargadas son locales y se crean en cada ordenador.

## Compilar

En Windows con .NET Framework 4.8 o 4.8.1 instalado, desde la raíz del proyecto ejecuta:

```powershell
.\Extras\Desarrollo\Compilar.ps1
```

El script compila el ejecutable y actualiza el ZIP portátil.

## Formatos de audio

El formato «Mejor audio» conserva la mejor pista que yt-dlp selecciona y usa WAV como alternativa cuando corresponde. También se puede elegir MP3 VBR de máxima calidad, M4A, WAV PCM u OGG Vorbis. El color de calidad se basa primero en la etiqueta de YouTube para cada pista y, si falta, en una estimación por códec y canales; una conversión no recupera información perdida en el audio de origen.

La disponibilidad de formatos y el funcionamiento de la extracción dependen de los datos que YouTube exponga en cada momento.
