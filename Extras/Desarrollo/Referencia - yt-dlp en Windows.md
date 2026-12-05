# yt-dlp — Guía rápida para Windows (PowerShell)

Descarga audio y vídeo de YouTube y otras páginas compatibles. Ejecutar los comandos en PowerShell. Sustituir `URL` por el enlace correspondiente, manteniendo las comillas. Usar para contenido que tengas autorización para descargar.

## 1. Instalación (solo una vez)

```powershell
winget install --id yt-dlp.yt-dlp --exact --source winget
```

El paquete instala también sus dependencias (FFmpeg y Deno). Si ya están instaladas, no hace falta repetir la instalación. Cerrar y volver a abrir PowerShell después de instalar.

Comprobar la instalación:

```powershell
yt-dlp --version
ffmpeg -version
deno --version
```

Si PowerShell no reconoce los comandos, refrescar el PATH de la sesión:

```powershell
$env:Path = [System.Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [System.Environment]::GetEnvironmentVariable('Path','User')
```

## 2. Descargar MP3 a 320 kbps

```powershell
yt-dlp -f bestaudio -x --audio-format mp3 --audio-quality 320K --no-playlist --add-metadata -P "$HOME\Downloads" "URL"
```

Selecciona la mejor pista de audio disponible y la convierte a MP3 de 320 kbps. No mejora la calidad de la fuente; minimiza la pérdida adicional de la conversión.

### Descargar varios MP3 de una vez

```powershell
yt-dlp -f bestaudio -x --audio-format mp3 --audio-quality 320K --no-playlist --add-metadata -P "$HOME\Downloads" "https://youtu.be/efGHBCa9JDA" "https://youtu.be/suNMZsDq2KU"
```

## 3. Descargar audio original sin reconversión (máxima fidelidad)

```powershell
yt-dlp -f bestaudio --no-playlist -P "$HOME\Downloads" "URL"
```

Normalmente obtendrás un archivo WebM/Opus o M4A/AAC. Conserva la pista de audio sin volver a comprimirla.

## 4. Descargar vídeo a máxima calidad disponible

```powershell
yt-dlp -f "bv*+ba/b" --no-playlist -P "$HOME\Downloads" "URL"
```

## 5. Descargar vídeo MP4 compatible con la mayoría de reproductores

```powershell
yt-dlp -f "bv*[ext=mp4][vcodec^=avc1]+ba[ext=m4a]/b[ext=mp4][vcodec^=avc1]" --merge-output-format mp4 --no-playlist -P "$HOME\Downloads" "URL"
```

Prioriza H.264 y audio M4A. Puede ofrecer menor resolución que el comando de máxima calidad o no encontrar un formato compatible.

## 6. Descargar una lista de reproducción completa en MP3

```powershell
yt-dlp -f bestaudio -x --audio-format mp3 --audio-quality 320K --yes-playlist --add-metadata -P "$HOME\Downloads" -o "%(playlist_title)s/%(playlist_index)03d - %(title)s.%(ext)s" "URL_DE_LA_LISTA"
```

## 7. Consultar todos los formatos disponibles de un vídeo

```powershell
yt-dlp -F --no-playlist "URL"
```

## 8. Actualizar yt-dlp cuando deje de funcionar

```powershell
winget upgrade --id yt-dlp.yt-dlp --exact --source winget
```

Actualizar también las dependencias si es necesario:

```powershell
winget upgrade --id yt-dlp.FFmpeg --exact --source winget
winget upgrade --id DenoLand.Deno --exact --source winget
```

## 9. Atajos opcionales para PowerShell

Pega estas funciones en PowerShell para usar comandos cortos durante la sesión:

```powershell
function yt-mp3 {
    yt-dlp -f bestaudio -x --audio-format mp3 --audio-quality 320K --no-playlist --add-metadata -P "$HOME\Downloads" @args
}
function yt-audio {
    yt-dlp -f bestaudio --no-playlist -P "$HOME\Downloads" @args
}
function yt-video {
    yt-dlp -f 'bv*+ba/b' --no-playlist -P "$HOME\Downloads" @args
}
```

Ejemplos:

```powershell
yt-mp3 "URL"
yt-mp3 "URL1" "URL2"
yt-audio "URL"
yt-video "URL"
```

Para conservar las funciones permanentemente, abrir el perfil de PowerShell y añadir las tres funciones al final del archivo:

```powershell
if (!(Test-Path $PROFILE)) { New-Item -ItemType File -Path $PROFILE -Force | Out-Null }
notepad $PROFILE
```

Guardar y reiniciar PowerShell. Si la política de ejecución de tu equipo impide cargar el perfil, puedes seguir utilizando los comandos completos sin cambiar dicha política.

## Notas

- Los archivos se guardan en `$HOME\Downloads`. Cambia esa ruta si quieres otra carpeta.
- Puedes cancelar una descarga con Ctrl+C.
- Si un vídeo no funciona, actualiza yt-dlp y consulta los mensajes de error.
- Repositorio oficial: https://github.com/yt-dlp/yt-dlp
- Documentación de opciones: https://github.com/yt-dlp/yt-dlp#usage-and-options
