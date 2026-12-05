# Emilio Reato Y2Mate

Descargador de audio y vídeo de YouTube para Windows. Pegas un enlace, revisas las pistas disponibles y eliges cómo guardar el contenido. La aplicación prioriza el audio y muestra la calidad de origen, la tasa de salida estimada y el tamaño aproximado.

[**Descargar la versión portátil (.zip)**](Extras/Para%20compartir%20-%20Descarga%20Local.zip)

![Interfaz de Emilio Reato Y2Mate, con una vista previa de ejemplo](assets/interfaz.png)

*Vista renderizada desde la interfaz del proyecto; los datos del vídeo son ilustrativos.*

## Qué incluye

- Audio en Mejor audio, MP3, M4A, WAV, OGG y Opus; vídeo en MP4.
- Vista previa de la calidad de la pista de YouTube, la tasa estimada en kbps y el tamaño previsto.
- Indicador de compatibilidad con FL Studio junto al formato de salida seleccionado cuando corresponde.
- Opción Key Finder para analizar tonalidad y BPM cuando la detección es fiable.

## Empezar

1. Descarga el ZIP portátil y descomprímelo.
2. Ejecuta `Abrir Descarga Local.exe`.
3. Pega un enlace, elige formato y destino, y pulsa **Descargar audio** o **Descargar vídeo**.

**Requisitos:** Windows de 64 bits y .NET Framework 4.8 o 4.8.1. Hace falta conexión a Internet para descargar contenido y preparar las herramientas. La aplicación obtiene yt-dlp y Deno automáticamente, y prepara FFmpeg cuando hace falta; no tienes que instalarlos por separado.

## Código fuente

El repositorio incluye el ejecutable, el paquete portátil, la guía de uso y el código C# y XAML en `Extras/Desarrollo`. Para compilar desde Windows, ejecuta `Extras/Desarrollo/Compilar.ps1`.
