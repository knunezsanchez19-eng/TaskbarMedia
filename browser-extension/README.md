# Extensión de navegador — TaskbarMedia Sync

Conecta **automáticamente cualquier sitio web con audio o video** (incluyendo soporte dedicado para **YouTube Music, YouTube, Apple Music Web, Spotify Web, Deezer, SoundCloud y TIDAL Web**) con **TaskbarMedia** usando el puente local `127.0.0.1:48621`, sin necesidad de cambiar manualmente los permisos de datos del sitio.

## ¿Qué incluye?
- **Detección automática en todos los sitios HTTP/HTTPS:** no requiere configurar permisos sitio por sitio; solo se activa cuando detecta reproducción real para evitar consumo innecesario en otras pestañas.
- **Volumen interno y silencio** sincronizados con el reproductor web (no solo el mezclador de Windows).
- **Botón de aleatorio** en tiempo real en los servicios que lo soportan.
- **Cola de reproducción con carátulas** (YouTube Music, Spotify Web y Apple Music Web).
- **Carátulas en alta resolución** (`mediaSession.metadata.artwork` y miniaturas HQ de YouTube).

## Instalación paso a paso

Primero, descarga y **descomprime** `TaskbarMedia-Extension.zip` (o usa la carpeta `browser-extension/` del repositorio) en una ubicación fija de tu PC (por ejemplo, `Documentos\TaskbarMedia-Extension`).

> **Importante:** no borres ni muevas la carpeta después de instalarla, ya que el navegador la lee desde esa ubicación.

### Google Chrome
1. Abre `chrome://extensions`.
2. Activa **Modo de desarrollador** (esquina superior derecha).
3. Pulsa **Cargar descomprimida** y selecciona la carpeta descomprimida (donde está `manifest.json`).

### Brave
1. Abre `brave://extensions`.
2. Activa **Modo de desarrollador** (esquina superior derecha).
3. Pulsa **Cargar descomprimida** y elige la carpeta descomprimida.

### Microsoft Edge
1. Abre `edge://extensions`.
2. Activa **Modo de desarrollador** (panel izquierdo).
3. Pulsa **Cargar extensión desempaquetada** y selecciona la carpeta descomprimida.

### Opera / Opera GX
1. Abre `opera://extensions`.
2. Activa **Modo de desarrollador** (esquina superior derecha).
3. Pulsa **Cargar descomprimida** y selecciona la carpeta descomprimida.

### Vivaldi
1. Abre `vivaldi://extensions`.
2. Activa **Modo de desarrollador** (esquina superior derecha).
3. Pulsa **Cargar descomprimida** y selecciona la carpeta descomprimida.

### Firefox (121+) / LibreWolf / Waterfox / Floorp / Zen
1. Abre `about:debugging#/runtime/this-firefox`.
2. Pulsa **Cargar complemento temporal…**.
3. Selecciona el archivo `manifest.json` dentro de la carpeta descomprimida.

*(En navegadores basados en Firefox, los complementos sin firmar cargados desde `about:debugging` son temporales y se deben volver a cargar al reiniciar el navegador, salvo en Firefox Developer Edition / Nightly con `xpinstall.signatures.required` en `false` o empaquetando/firmando la extensión en AMO.)*

## Uso
1. Abre **TaskbarMedia.exe** en tu PC.
2. Reproduce música o video en cualquier pestaña compatible (`http://` o `https://`).
3. La extensión se vincula automáticamente sin interferir con la app de escritorio de **Spotify**.

> **Nota:** en páginas internas del navegador (`chrome://`, `brave://`, `edge://`, nueva pestaña o tiendas de extensiones), el navegador siempre muestra *"No se pueden leer ni cambiar los datos del sitio web"* por seguridad. En cualquier sitio web normal funciona de forma automática.
