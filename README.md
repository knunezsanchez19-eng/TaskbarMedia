# TaskbarMedia

Widget ligero de controles multimedia para la **barra de tareas de Windows 10 (1809+) y Windows 11**, compatible con **Spotify**, **Apple Music**, **YouTube Music**, **TIDAL**, **Deezer**, **Amazon Music**, **SoundCloud**, **VLC** y todos los principales navegadores (**Chrome, Brave, Edge, Firefox, Opera, Opera GX, Vivaldi, Arc, Zen, LibreWolf, Waterfox, Floorp, Thorium**, etc.).

Compilado directamente con C# / WPF / WinRT (`csc.exe` incluido en Windows) — **sin Electron, sin WebView2, sin dependencias externas**.

## Características
- **Widget compacto en la barra de tareas (izquierda):**
  - Fondo oscuro translúcido integrado en la barra de Windows 11.
  - Carátula redondeada, título y artista.
  - Botones de **Retroceder**, **Reproducir / Pausar** y **Siguiente** sin robar foco de la ventana o juego activo.
  - Barra de progreso inferior redondeada y **rueda del ratón** para subir o bajar el volumen de la app activa.
  - **Visibilidad automática:** aparece solo cuando hay multimedia abierta; si cierras Spotify o el navegador, desaparece. También se oculta automáticamente en **pantalla completa** o si se oculta la barra de tareas.
- **Panel expandido (al dejar el cursor 1 segundo o hacer clic):**
  - Dos estilos intercambiables desde el engranaje (`⚙`) o clic derecho → **`Estilo del panel`**:
    - **`Amplio (vertical)`:** diseño tipo tarjeta con portada grande centrada (`148×148`), estado de conexión, 5 controles limpios y volumen de ancho completo.
    - **`Compacto (horizontal)`:** diseño clásico horizontal ajustado sin espacios vacíos, con engranaje de ajustes incluido.
  - **Botones minimalistas sin círculo** en el color dinámico de la portada (tanto en la barra como en el panel expandido).
  - **Selector segmentado con logos oficiales en alta resolución (`64×64`)** de cada app abierta (Spotify, Brave, Chrome, Edge, Firefox, etc.) mediante `IShellItemImageFactory`.
  - **Portada HD real:** en Spotify y navegadores compatibles descarga la imagen original en alta resolución (`640×640` / mejor `artwork` de `mediaSession`).
  - **Barra de progreso recta** interactiva (clic/arrastre) con tiempo transcurrido y **duración total exacta** (sin signo negativo).
  - **Control de volumen por aplicación** (CoreAudio) y **sincronización bidireccional real** de volumen interno, aleatorio y cola en **Spotify** (y reproductores web con la extensión opcional de navegador).
  - **Botón de aleatorio** en Spotify y en cualquier app o servicio web compatible.
  - **Cola de reproducción (`Cola`) persistente con carátulas** y barra de desplazamiento oscura delgada (si la dejas abierta, se mantiene abierta al cerrar y reabrir el panel).
  - **Fijado inteligente en la última app activa:** si pausas Spotify mientras un video/reel sigue en el navegador, el widget permanece en Spotify hasta que cambies manualmente o cierres la app.
  - Se cierra automáticamente al retirar el cursor (~0.45 s), hacer clic fuera o presionar `Esc`.
  - **Doble clic** en la carátula para traer la app al frente.
- **Menú contextual (clic derecho en el widget o icono de bandeja):**
  - Cambiar reproductor activo.
  - **Posición en barra** (`Automático`, `Izquierda`, `Centro`, `Derecha`): en modo `Automático` detecta dónde están los iconos del sistema (Windows 11 centrado → coloca el widget a la `Izquierda`; Windows 11 con iconos a la izquierda o Windows 10 → lo coloca en el `Centro`). En `Derecha` se ubica junto a la bandeja del sistema sin tapar el reloj.
  - Color de acento (`Dinámico`, `Rosa`, `Verde Spotify`, `Cian`, `Violeta`).
  - Tamaño en barra (`Compacto 240 px`, `Normal 292 px`, `Amplio 348 px`).
  - Ocultar temporalmente / Mostrar.
  - **Iniciar con Windows**.

## Rendimiento
Optimizado con renderizado ligero de WPF (`RenderMode.SoftwareOnly`), sombra multicapa sin `DropShadowEffect`, cachés acotados de portadas, conexiones HTTP sin `KeepAlive` persistente y recorte automático de memoria en reposo (`SetProcessWorkingSetSize`):
- **CPU:** `~0.1%` en reposo
- **RAM:** `~16 MB` Working Set en reposo (`~50 MB` privada)
- **Handles:** `~575–765`
- **Binario:** `~135 KB` portátil

## Compilación
Requiere únicamente Windows 10/11 (usa `csc.exe` de .NET Framework 4.x incluido en el sistema):

```bat
build.bat
```

O con PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Esto genera `TaskbarMedia.exe` y `app.ico`.

## Estructura del proyecto
```text
TaskbarMedia-Extension.zip  # Extensión universal lista para descomprimir e instalar en el navegador

src/
├── Program.cs              # Punto de entrada, instancia única, bandeja y menús
├── MediaController.cs      # Integración WinRT GSMTC (sesiones, metadatos, carátulas, controles)
├── TaskbarWidgetWindow.cs  # Widget translúcido anclado a la izquierda de la barra de tareas
├── FlyoutCardWindow.cs     # Panel expandido con hover de 1 s, brillo dinámico y controles
├── UiHelpers.cs            # Iconos vectoriales, ecualizador animado, barra de progreso y volumen
├── AudioVolume.cs          # Interop CoreAudio COM para volumen por aplicación
├── SpotifyBridge.cs        # Puente local loopback (127.0.0.1:48621) para sync con Spotify
├── ColorExtractor.cs       # Extracción de color dominante vibrante de la carátula
├── NativeMethods.cs        # P/Invoke Win32 (barra de tareas, DPI, pantalla completa, z-order)
└── AppSettings.cs          # Configuración persistente, auto-inicio e icono

spicetify-extension/
└── taskbar-media-sync.js   # Extensión opcional para vincular volumen, aleatorio, cola y portada HD en Spotify

browser-extension/
├── manifest.json           # Extensión universal MV3 (Chrome, Brave, Edge, Opera, Vivaldi, Firefox 121+)
├── background.js           # Service worker que conecta el navegador con 127.0.0.1:48621?src=browser
├── content.js              # Detección automática en cualquier sitio web y control dedicado de plataformas
└── README.md               # Manual completo de instalación en navegador
```

## Extensión de navegador (opcional)
Permite sincronizar **volumen interno, silencio, botón de aleatorio, cola de reproducción y carátulas HD** desde cualquier sitio web (con soporte dedicado para **YouTube Music, YouTube, Apple Music Web, Spotify Web, Deezer, SoundCloud y TIDAL Web**).

> La extensión detecta los sitios `http://` y `https://` **automáticamente**, sin necesidad de cambiar manualmente los permisos de datos del sitio, y solo se activa cuando hay reproducción real.

1. Descarga [`TaskbarMedia-Extension.zip`](./TaskbarMedia-Extension.zip) (también disponible en la pestaña [Releases](https://github.com/knunezsanchez19-eng/TaskbarMedia/releases/latest)) y **descomprímelo** en una carpeta fija de tu PC.
2. Instálala según tu navegador:
   - **Chrome** (`chrome://extensions`), **Brave** (`brave://extensions`), **Edge** (`edge://extensions`), **Opera / Opera GX** (`opera://extensions`) o **Vivaldi** (`vivaldi://extensions`):
     1. Activa **Modo de desarrollador**.
     2. Pulsa **Cargar descomprimida** (en Edge: *Cargar extensión desempaquetada*).
     3. Selecciona la carpeta descomprimida donde está `manifest.json`.
   - **Firefox 121+ / LibreWolf / Waterfox / Floorp / Zen** (`about:debugging#/runtime/this-firefox`):
     1. Pulsa **Cargar complemento temporal…**.
     2. Selecciona `manifest.json` dentro de la carpeta descomprimida.
3. Abre **TaskbarMedia.exe** y reproduce audio o video en cualquier pestaña. Se vinculará automáticamente sin interferir con la app de escritorio de **Spotify**.

Consulta el manual completo en [`browser-extension/README.md`](./browser-extension/README.md).

## Sincronización bidireccional de volumen con Spotify (opcional)
Sin Spicetify, la barra de volumen controla el **volumen por app de Windows (CoreAudio)**. Si usas **Spicetify**, puedes vincularla directamente a la barra interna de Spotify (en ambos sentidos):

```powershell
Copy-Item .\spicetify-extension\taskbar-media-sync.js "$env:APPDATA\spicetify\Extensions\" -Force
spicetify config extensions taskbar-media-sync.js
spicetify apply
```

Cuando Spotify no tiene la extensión (o cuando reproduces un video en el navegador), TaskbarMedia usa automáticamente CoreAudio.

## Licencia
MIT
