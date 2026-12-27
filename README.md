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
Optimizado con renderizado ligero de WPF (`RenderMode.SoftwareOnly`), sombra multicapa sin `DropShadowEffect`, caché de metadatos WinRT y limpieza estricta de handles:
- **CPU:** `~0.1%` en reposo
- **RAM:** `~73–83 MB` Working Set (`~43–49 MB` privada)
- **Handles:** `~485–615`
- **Binario:** `~128 KB` portátil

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
├── content.js              # Control de YouTube Music, YouTube, Apple Music Web, Spotify Web, Deezer, SoundCloud y TIDAL Web
└── README.md               # Instrucciones de instalación en navegador
```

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
