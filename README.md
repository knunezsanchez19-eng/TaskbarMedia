# TaskbarMedia

Widget ligero de controles multimedia para la **barra de tareas de Windows 10 (1809+) y Windows 11**, compatible con **Spotify** y **videos/audio del navegador** (Brave, Chrome, Edge, Firefox, Opera, Vivaldi, Arc, etc.).

Compilado directamente con C# / WPF / WinRT (`csc.exe` incluido en Windows) — **sin Electron, sin WebView2, sin dependencias externas**.

## Características
- **Widget compacto en la barra de tareas (izquierda):**
  - Fondo oscuro translúcido integrado en la barra de Windows 11.
  - Carátula redondeada, título y artista.
  - Botones de **Retroceder**, **Reproducir / Pausar** y **Siguiente** sin robar foco de la ventana o juego activo.
  - Barra de progreso inferior redondeada y **rueda del ratón** para subir o bajar el volumen de la app activa.
  - **Visibilidad automática:** aparece solo cuando hay multimedia abierta; si cierras Spotify o el navegador, desaparece. También se oculta automáticamente en **pantalla completa** o si se oculta la barra de tareas.
- **Panel expandido (al dejar el cursor 1 segundo o hacer clic):**
  - Brillo ambiental y **color de acento dinámico** extraído de la carátula.
  - Carátula grande con **ecualizador animado** en la esquina.
  - **Barra de progreso recta** interactiva (clic/arrastre para adelantar o retroceder) con tiempos transcurrido/restante.
  - **Control de volumen por aplicación** (CoreAudio COM interop) con botón de silenciar, y **sincronización bidireccional real con la barra interna y el modo aleatorio de Spotify** mediante la extensión opcional de Spicetify (`spicetify-extension/taskbar-media-sync.js`).
  - **Botón de aleatorio exclusivo de Spotify** (oculto automáticamente cuando el reproductor activo es un navegador).
  - **Fijado inteligente en la última app activa:** si pausas Spotify mientras hay un video/reel en el navegador, el widget permanece en Spotify hasta que cambies manualmente o cierres la app.
  - Selector de fuente cuando tienes varias apps reproduciendo a la vez (`Spotify`, `Brave`, etc.).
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
- **CPU:** `~0.09%` en reposo
- **RAM:** `~74 MB` Working Set (`~45 MB` privada)
- **Handles:** `~500`
- **Binario:** `~98 KB` portátil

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
└── taskbar-media-sync.js   # Extensión opcional para vincular el volumen interno de Spotify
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
