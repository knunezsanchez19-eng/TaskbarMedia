# Extensión de navegador — TaskbarMedia Sync

Conecta **YouTube Music, YouTube, Apple Music Web, Spotify Web, Deezer, SoundCloud y TIDAL Web** con **TaskbarMedia** usando el puente local `127.0.0.1:48621`.

Ofrece:
- **Volumen interno y silencio** sincronizados con el reproductor web (no solo el mezclador de Windows).
- **Botón de aleatorio** en tiempo real en los servicios que lo soportan.
- **Cola de reproducción con carátulas** (YouTube Music, Spotify Web y Apple Music Web).

## Instalación en Chrome, Brave, Edge, Opera o Vivaldi
1. Abre la página de extensiones de tu navegador (`chrome://extensions`, `brave://extensions` o `edge://extensions`).
2. Activa **Modo desarrollador**.
3. Pulsa **Cargar descomprimida** y selecciona esta carpeta: `browser-extension/`.

## Instalación en Firefox (121+)
1. Abre `about:debugging#/runtime/this-firefox`.
2. Pulsa **Cargar complemento temporal…** y elige `browser-extension/manifest.json`.
   *(Para instalación permanente en Firefox puedes empaquetarla/firmarla desde AMO o usar `manifest.json` en Firefox Developer Edition.)*

## Uso
Con **TaskbarMedia.exe** ejecutándose, abre cualquier pestaña de música compatible. El control se vincula automáticamente y no interfiere con la conexión de la app de escritorio de **Spotify**.
