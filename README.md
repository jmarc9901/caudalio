# Caudalio

[![CI](https://github.com/jmarc9901/caudalio/actions/workflows/ci.yml/badge.svg)](https://github.com/jmarc9901/caudalio/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/jmarc9901/caudalio)](https://github.com/jmarc9901/caudalio/releases/latest)
[![Licencia: AGPL-3.0](https://img.shields.io/badge/licencia-AGPL--3.0-blue.svg)](LICENSE)
![Windows 10/11 x64](https://img.shields.io/badge/Windows-10%2F11%20x64-0078D4.svg)
![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4.svg)

**Caudalio** (de *caudal* + I/O) es una aplicación de escritorio para Windows
que responde a cinco preguntas:

1. ¿A qué velocidad entra y sale la conexión de este PC?
2. ¿Entre qué dispositivos de la red se reparte?
3. ¿Cuánto ancho de banda consume cada uno?
4. ¿Qué software exacto lo está consumiendo (nombre, ruta y editor)?
5. ¿Se puede limitar o redirigir el tráfico de un software concreto?

*Read this in [English](README.en.md).*

**Estado: producto final v1.0.** Aplicación WPF completa, con ejecutable
autocontenido, instalador, pruebas unitarias, integración continua y releases
automáticas en GitHub. Monitor en vivo por proceso, histórico con exportación,
test de velocidad de línea, descubrimiento de la red local, límites de subida
por aplicación con QoS, bandeja del sistema, cierre a bandeja, arranque con
Windows y aviso de actualizaciones.

**Desarrollador:** Juan Marcos Bravo Medina - JMarc · Santiago de Cuba, Cuba ·
<https://github.com/jmarc9901/caudalio>

---

## Descargar e instalar

Última versión publicada:
<https://github.com/jmarc9901/caudalio/releases/latest>

| Archivo | Para qué sirve |
|---|---|
| `Caudalio-Setup-1.0.1.exe` | Instalador (Inno Setup): copia el programa en `Archivos de programa`, crea accesos directos y permite iniciar con Windows |
| `Caudalio.exe` | Versión portable autocontenida (win-x64, .NET 8 incluido): no hace falta instalar nada |
| `Caudalio-1.0.1-win-x64.zip` | Carpeta portable con `Caudalio.exe`, `LEEME.txt` y `LICENSE` |
| `SHA256SUMS.txt` | Hashes SHA-256 para comprobar la descarga |

```powershell
# Comprobar la integridad de lo descargado
Get-FileHash .\Caudalio.exe -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```

- Pide UAC al arrancar: la sesión ETW del kernel exige administrador.
- Una sola instancia; si ya está abierto, avisa y se cierra.
- El ejecutable actual **no está firmado** con un certificado comercial, así que
  SmartScreen puede avisar la primera vez (ver [Firma de código](#firma-de-código)).

---

## Qué es viable y qué no

| Función | Viabilidad en Windows | Técnica |
|---|---|---|
| Velocidad total del PC | Completa | Contadores de interfaz (`GetIPStatistics`) |
| Velocidad real de la línea | Completa | Test propio de descarga/subida contra servidor |
| Consumo por software | Completa | ETW `Microsoft-Windows-Kernel-Network` (PID + bytes) |
| Identidad del software | Completa | Ruta + versión + editor + firma Authenticode/catálogo |
| Dispositivos de la LAN | Completa | ARP + barrido de ping + DNS inverso/NetBIOS + OUI |
| Tráfico por dispositivo | **Parcial** | Requiere leerlo del router (SNMP/OpenWrt/MikroTik/Fritz!Box) o un agente en cada equipo. Desde el PC no se puede ver |
| Limitar la subida por proceso | **Completa** | QoS de Windows (`New-NetQosPolicy` + `ThrottleRate`) |
| Limitar la descarga por proceso | **No sin driver** | Requiere driver WFP firmado |
| Redirigir tráfico de un software | **Condicionada** | Proxy local SOCKS5 o adaptador TUN. Selectivo y garantizado exige driver WFP firmado |

Resumen: la monitorización completa no necesita driver. La limitación de subida
sí se puede hacer con QoS; limitar la descarga o redirigir de forma garantizada
necesita un driver firmado.

---

## Producto final (v1.0)

### Secciones

| Sección | Contenido |
|---|---|
| **En vivo** | Totales de la tarjeta, gráfica de 3 minutos, tabla de procesos con editor y firma, pausar/reanudar, limpiar |
| **Histórico** | Rangos de 6 h / 24 h / 7 d / 30 d, totales, media, serie temporal por intervalo, ranking por aplicación, exportación CSV |
| **Red local** | Barrido de la subred, tabla ARP, fabricante por OUI, nombre por DNS inverso/NetBIOS, tipo de dispositivo, estado y última vez visto |
| **Velocidad** | Latencia, jitter, descarga y subida reales con progreso y barra, historial de tests |
| **Límites** | Tope de subida por aplicación con QoS de Windows, alta y baja de reglas, reaplicación al arrancar |
| **Ajustes** | Retención del histórico, minimizar y cerrar a bandeja, inicio con Windows, URLs del test, carpeta de datos, borrado del histórico, actualizaciones y «Acerca de» |

![Vista en vivo](docs/ui-01-en-vivo.png)

![Vista histórico](docs/ui-02-historico.png)

![Vista red local](docs/ui-03-red-local.png)

Resto de capturas: `docs/ui-04-velocidad.png`, `docs/ui-05-limites.png`,
`docs/ui-06-ajustes.png` y `docs/ui-07-acerca.png` (tarjeta «Acerca de» con el
desarrollador y el comprobador de actualizaciones).

### Cómo funciona

- **En vivo**: ETW del kernel atribuye bytes a cada PID; los contadores de la
  tarjeta dan el total real. El loopback se excluye y se cuenta aparte.
- **Identidad**: nombre, ruta, editor y firma (Authenticode incrustada o catálogo
  de Windows, que es lo correcto para binarios del sistema).
- **Histórico**: SQLite con una fila por proceso y segundo. Retención
  configurable (7 días por defecto).
- **Velocidad**: descarga y subida medidas contra `speed.cloudflare.com`
  contando bytes reales; latencia media y jitter de 5 muestras.
- **Red local**: ping a la subred (máx. 512 hosts, se limita al /24 si la red es
  mayor), lectura de ARP, prefijos OUI descargados una vez y cacheados, nombre
  por DNS inverso y NBSTAT.
- **Límites**: `New-NetQosPolicy -AppPathNameMatchCondition ... -ThrottleRateActionBitsPerSecond`.
  Las directivas se llaman `CAUD_<12 hex>` (SHA-1 de la ruta en minúsculas), se
  guardan en la base de datos y se reaplican al arrancar si faltan.
- **Actualizaciones**: consulta la API pública de GitHub Releases
  (`/releases/latest`); si hay una versión mayor, muestra el aviso y abre la
  descarga en el navegador. No descarga ni ejecuta binarios por su cuenta.

### Datos

Carpeta `%LOCALAPPDATA%\Caudalio\`:

| Fichero | Contenido |
|---|---|
| `history.db` | Histórico SQLite (`ticks`, `usage`, `devices`, `speedtests`, `limits`) |
| `app.log` | Arranque, errores y trazas de diagnóstico |
| `settings.json` | Preferencias |
| `oui-prefixes.txt` | Caché de fabricantes MAC |

La carpeta de datos no se borra al desinstalar: así se conserva el histórico si
se reinstala. Para eliminarla, bórrala a mano o usa «Borrar todo el histórico»
en Ajustes.

### Bandeja, cierre y arranque

- Al minimizar se oculta a la bandeja (configurable). Doble clic o menú para
  abrir.
- Al cerrar la ventana con la X, la aplicación **sigue en la bandeja y la
  captura continúa** (configurable en Ajustes → Ventana). Para salir del todo:
  clic derecho en el icono → «Salir».
- «Iniciar con Windows» crea una tarea programada `ONLOGON` con `HIGHEST` para
  arrancar elevada sin pedir UAC en cada sesión. El instalador ofrece la misma
  opción como tarea adicional.

### Actualizaciones

En Ajustes → Actualizaciones, «Buscar actualizaciones» consulta
`https://api.github.com/repos/jmarc9901/caudalio/releases/latest`. Si hay una
versión más reciente muestra un botón «Descargar X.Y.Z» que abre el ejecutable
portable o la página del release en el navegador. También se comprueba de forma
silenciosa al abrir Ajustes por primera vez.

### Limitaciones conocidas

- **Requiere elevación.** Sin administrador no se puede abrir la sesión ETW; la
  app avisa y se cierra.
- **La cobertura ETW no llega al 100%.** ETW cuenta payload IP; la tarjeta cuenta
  también cabeceras de enlace. La barra de estado muestra el porcentaje real. El
  tráfico de solo ACKs no tiene payload y no se contabiliza.
- **QoS limita solo la subida.** Windows no ofrece tope de descarga por proceso
  sin driver de kernel. La interfaz lo explica y no promete lo que no hace.
- **Los límites se aplican por ruta de ejecutable**, no por instancia concreta.
  Si el ejecutable usa un nombre relativo, se reintenta por nombre de fichero.
- **El tráfico por dispositivo de la LAN no está incluido**: exige SNMP o API del
  router y depende del modelo.
- **Reutilización de PID.** La identidad se cachea por PID durante la sesión.
- **El test de velocidad depende de la red.** Usa Cloudflare por defecto; las
  URLs se pueden cambiar en Ajustes.
- **Captura solo con la app en marcha.** Al cerrarse a la bandeja sigue
  capturando; si se sale desde el menú de la bandeja o se apaga el equipo, se
  detiene. El motor está aislado en `Caudalio.Core`; pasarlo a servicio Windows
  (fase 2b) solo cambia el transporte.
- **Ejecutable sin firma comercial.** SmartScreen avisará mientras no haya
  certificado; el flujo de firma ya está preparado en CI.

---

## Compilar, probar y publicar

Requisitos: Windows 10/11 x64, [SDK de .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0)
y, para el instalador, [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
# Todo en uno: pruebas + ejecutable + ZIP + instalador + hashes
./scripts/build.ps1 -Installer

# Equivalente manual
dotnet build Caudalio.sln -c Release
dotnet test tests\Caudalio.Core.Tests\Caudalio.Core.Tests.csproj -c Release

dotnet publish src\Caudalio.App\Caudalio.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false `
  -o dist

& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\Caudalio.iss /DMyAppVersion=1.0.1
```

Resultado en `dist\`:

- `Caudalio.exe` (unos 74 MB comprimido, autocontenido).
- `Caudalio-Setup-1.0.1.exe` (instalador, unos 69 MB).
- `Caudalio-1.0.1-win-x64.zip` (portable con LEEME y licencia).
- `SHA256SUMS.txt`.

`dist\*.exe` y `dist\*.zip` están en `.gitignore`: los binarios se publican como
assets del release, no en el historial de git.

### Pruebas

`tests\Caudalio.Core.Tests` usa xUnit y cubre 95 casos del motor sin UI:
ajustes, directivas QoS (incluidos nombres, scripts y variables de entorno),
análisis OUI/ARP/NBSTAT, detección de loopback, histórico SQLite (totales,
ranking, serie, CSV escapado, límites, dispositivos, velocidad, purga y
borrado), comparación de versiones y modelos.

### Integración continua y releases

- `.github/workflows/ci.yml`: en cada push a `main` y en cada pull request
  restaura, compila en Release, ejecuta las 95 pruebas, publica el ejecutable y
  lo sube como artefacto.
- `.github/workflows/release.yml`: al empujar una etiqueta `v*` comprueba que la
  etiqueta coincide con `<Version>` de `Directory.Build.props`, repite pruebas,
  firma si hay certificado, genera instalador, ZIP y hashes, y crea el release de
  GitHub con `Caudalio.exe`, `Caudalio-Setup-<versión>.exe`, el ZIP y
  `SHA256SUMS.txt`.

Para publicar una versión nueva:

```powershell
# 1. Subir <Version> en Directory.Build.props y actualizar CHANGELOG.md
# 2. Confirmar y etiquetar
git tag v1.0.2
git push origin v1.0.2
```

`Directory.Build.props` es la única fuente de la versión: de ahí la heredan los
proyectos, la barra lateral, «Acerca de», el instalador y el workflow de release.

---

## Firma de código

El repositorio está preparado para firmar sin cambiar el flujo:

1. Consigue un certificado de firma de código Authenticode (OV o EV) o una
   cuenta de Azure Trusted Signing.
2. Exporta el certificado como `.pfx` y codifícalo en base64.
3. En GitHub → Settings → Secrets and variables → Actions, crea los secretos
   `SIGNING_PFX_BASE64` y `SIGNING_PFX_PASSWORD` (opcionalmente la variable
   `SIGNING_TIMESTAMP_URL`; por defecto `http://timestamp.digicert.com`).
4. El workflow `release` firmará `Caudalio.exe` y el instalador con
   `scripts\sign.ps1` (signtool con SHA-256 y sello de tiempo) antes de publicar.

En local:

```powershell
$env:SIGNING_PFX_PATH = "C:\certs\caudalio.pfx"
$env:SIGNING_PFX_PASSWORD = "***"
./scripts/build.ps1 -Installer -Sign
```

Sin certificado el flujo sigue funcionando y publica los binarios sin firmar.
La firma elimina el aviso de editor desconocido; la reputación de SmartScreen se
construye con el tiempo y las descargas.

---

## Diagnóstico sin ventana

| Argumento | Efecto |
|---|---|
| `--smoke <segundos>` | Arranca el motor, captura N segundos, escribe el histórico y sale con código 0 |
| `--smoke-ui <ruta.png>` | Muestra la ventana 10 s y la renderiza a PNG |
| `--smoke-ui <carpeta>` | Renderiza las seis secciones y la tarjeta «Acerca de» a PNG (siete archivos) |
| `--smoke-lan` | Escanea la red, guarda dispositivos y registra el resultado |
| `--smoke-speed` | Ejecuta un test de velocidad y lo guarda |
| `--smoke-qos <exe>` | Aplica y quita un límite de 2 Mbps a un ejecutable |
| `--smoke-history` | Consulta totales, ranking, serie y exporta CSV |
| `--smoke-startup` | Crea, comprueba y borra la tarea programada de inicio |
| `--smoke-update` | Consulta GitHub Releases y registra si hay versión nueva |

Sirven para verificar una instalación o una compilación sin intervención manual.

---

## Verificación realizada (v1.0.1)

| Prueba | Resultado |
|---|---|
| Compilación Release | 0 errores, 0 advertencias |
| Pruebas unitarias | 95 superadas, 0 fallidas |
| Smoke del motor (6 s) | 5 ticks, histórico escrito, código 0 |
| Smoke de UI | 7 PNG renderizados (6 secciones + Acerca de), código 0 |
| Instalador silencioso | Instala, registra desinstalador y desinstala sin restos |
| Arranque normal del ejecutable publicado | Proceso vivo con bandeja y captura activa |
| Cierre a bandeja | Al cerrar la ventana el proceso sigue vivo y capturando |
| Comprobación de actualizaciones | `--smoke-update` contra el release publicado |
| Test de velocidad | Resultado real guardado en el histórico |
| Red local | 2 dispositivos: router TP-Link y un equipo con MAC aleatoria |
| QoS | Directiva `CAUD_*` aplicada, verificada y eliminada sobre `curl.exe` |
| Arranque con Windows | Tarea `Caudalio` creada, activa y eliminada |
| Histórico | Totales, ranking, serie y CSV correctos |
| Revisión final (v1.0.1) | QoS sin interpolación en PowerShell, versión única, CSV escapado y bloqueo de SQLite corregido |
| CI y release | Workflows en verde; release `v1.0.1` con ejecutable, instalador, ZIP y hashes |

Las capturas de `docs/ui-*.png` son renders reales del ejecutable publicado.

---

## Prototipo ETW (fase 1) — validado

Ubicación: `prototype/EtwProbe`.

### Ejecutar

```powershell
dotnet build prototype\EtwProbe\EtwProbe.csproj -c Release
.\prototype\EtwProbe\bin\Release\net8.0-windows\EtwProbe.exe --seconds 30 --top 15
```

Opciones:

| Opción | Descripción |
|---|---|
| `-s, --seconds <n>` | Duración de la captura (por defecto 15) |
| `-t, --top <n>` | Procesos por segundo a mostrar (por defecto 15) |
| `-d, --dump <n>` | Vuelca los primeros *n* eventos ETW en crudo (diagnóstico) |
| `-o, --out <ruta>` | Fichero de log (por defecto en `%TEMP%`) |

El ejecutable lleva un manifiesto con `requireAdministrator`: la sesión ETW del
kernel no se puede abrir sin elevación. Windows pedirá UAC al arrancarlo.

### Resultados de validación

Captura de 20 s descargando 5.41 MB con `powershell.exe`:

```
Tarjeta de red      : Rx      5.37 MB   Tx       213 KB
Atribuido a procesos: Rx      5.18 MB   Tx        632 B
Cobertura ETW       : Rx        96.4%   Tx         0.3%
Loopback (excluido): Rx      2.03 KB   Tx      2.03 KB

   PID  Proceso        Editor                  Recepcion
  1408  powershell     Microsoft Corporation      5.18 MB
```

- El proceso que descargó es **exactamente** el que aparece, con su editor.
- 96.4% de cobertura: la diferencia con la tarjeta son las cabeceras de enlace
  (Ethernet/IP), que ETW no cuenta. Es lo esperado.
- Firma detectada por las dos vías: `powershell.exe` → *catálogo*,
  `svchost.exe` → *Authenticode incrustada*.

Evidencia completa en `docs/evidencia-captura.log`.

### Hallazgos técnicos

Estos cuatro puntos salieron de la validación y condicionan el diseño del producto:

1. **IDs de evento estables.** Solo cuatro eventos por familia llevan bytes de
   usuario: TCP Send/Recv (`10/11` IPv4, `26/27` IPv6) y UDP Send/Recv
   (`42/43` IPv4, `58/59` IPv6). El resto (Connect, Disconnect, Retransmit,
   Accept, TcpCopy) se ignora para no duplicar cuentas.

2. **El loopback hay que filtrarlo.** Sin filtrar, ETW supera a la tarjeta
   (127.0.0.1 no pasa por la NIC) y las cifras dejan de cuadrar. Se contabiliza
   aparte.

3. **`size` es el payload IP, no el paquete completo.** Por eso ETW queda algo
   por debajo de la tarjeta, y el tráfico de solo ACKs (payload 0) es invisible.
   Es correcto para "ancho de banda útil", pero la UI debe explicarlo.

4. **Muchos binarios de Windows no llevan firma incrustada**, solo firma de
   catálogo (`notepad.exe`, `powershell.exe`). Verificar solo Authenticode los
   marcaría como "sin firma", que es falso. El prototipo ya consulta el catálogo
   (`CryptCATAdminEnumCatalogFromHash` + `WinVerifyTrust`).

---

## Arquitectura

```
┌─────────────────────────────────────────────────────────────┐
│  Aplicación WPF (elevada)                                   │
│                                                             │
│  ┌──────────────────────── Caudalio.Core ────────────────┐  │
│  │ ETW kernel │ Identidad/firma │ Interfaces │ QoS       │  │
│  │ Test de velocidad │ LAN/ARP/OUI │ Histórico SQLite    │  │
│  └───────────────────────────────────────────────────────┘  │
│  UI: En vivo · Histórico · Red · Velocidad · Límites · Ajustes │
└─────────────────────────────────────────────────────────────┘
```

En la fase 2 el motor corre dentro de la app. Pasarlo a un servicio Windows
(fase 2b) solo cambia el transporte, no la lógica.

---

## Roadmap

| Fase | Contenido | Estado |
|---|---|---|
| 1 | Captura ETW por proceso + identidad + firma | ✅ |
| 2 | App WPF + motor en librería + histórico SQLite | ✅ |
| 3 | Test de velocidad de línea (descarga/subida/latencia) | ✅ |
| 4 | Descubrimiento de dispositivos LAN (nombre, MAC, fabricante) | ✅ |
| 5 | Límites de subida por proceso con QoS (`New-NetQosPolicy`) | ✅ |
| 6 | Bandeja, cierre a bandeja, arranque con Windows y ajustes | ✅ |
| 7 | Instalador, CI, pruebas, actualizaciones y release en GitHub | ✅ |
| 8 | Firma comercial del ejecutable (certificado OV/EV o Azure Trusted Signing) | Flujo listo; falta certificado |
| 9 | Servicio Windows (captura sin sesión de usuario) + IPC | Pendiente |
| 10 | Lectura de tráfico por dispositivo vía router (SNMP/API) | Pendiente |
| 11 | Redirección selectiva (proxy SOCKS5 / TUN) | Pendiente |
| 12 | Control fino garantizado (driver WFP firmado) | Fase avanzada |

---

## Decisiones pendientes

- **Firma y distribución**: publicar un ejecutable sin firmar hace que
  SmartScreen avise. El flujo de firma ya está en CI; solo falta el certificado.
- **Driver WFP (fase 12)**: exige certificado EV y portal de Microsoft. Es la
  razón para dejar el control fino para el final.
- **Router de referencia**: conviene elegir 1–2 modelos objetivo (OpenWrt,
  MikroTik, Fritz!Box) antes de la fase 10.
- **Privacidad**: registrar rutas y editores de procesos es sensible; la
  retención y la exportación ya son configurables.

---

## Seguridad

Para informar de una vulnerabilidad usa el
[informe privado de GitHub](https://github.com/jmarc9901/caudalio/security/advisories/new)
o consulta [`SECURITY.md`](SECURITY.md). No abras un issue público.

## Licencia

Caudalio se distribuye bajo **GNU Affero General Public License v3.0**
(AGPL-3.0). Consulta [`LICENSE`](LICENSE). Puedes usarlo, estudiarlo,
modificarlo y redistribuirlo bajo los términos de esa licencia. Si necesitas
una licencia comercial para uso propietario sin las obligaciones de la AGPL,
contacta con el autor.

Copyright (c) 2026 Juan Marcos Bravo Medina (JMarc) - Santiago de Cuba.

## Estructura

```
Caudalio/
├─ Caudalio.sln
├─ README.md / README.en.md
├─ CHANGELOG.md · SECURITY.md · CONTRIBUTING.md · LICENSE
├─ Directory.Build.props            # Versión única del producto
├─ dist/
│  ├─ Caudalio.exe                  # Ejecutable autocontenido (generado, no versionado)
│  ├─ Caudalio-Setup-1.0.1.exe      # Instalador (generado, no versionado)
│  └─ LEEME.txt                     # Guía rápida incluida en el ZIP y el instalador
├─ docs/
│  ├─ evidencia-captura.log         # Captura real del prototipo (fase 1)
│  └─ ui-01-en-vivo.png … ui-07-acerca.png  # Renders del producto final
├─ installer/
│  └─ Caudalio.iss                  # Script de Inno Setup 6
├─ scripts/
│  ├─ build.ps1                     # Pruebas + publish + ZIP + instalador + hashes
│  └─ sign.ps1                      # Firma Authenticode opcional con signtool
├─ .github/
│  ├─ workflows/ci.yml              # Compilación y pruebas en cada push/PR
│  ├─ workflows/release.yml         # Release automático al empujar una etiqueta v*
│  ├─ ISSUE_TEMPLATE/ · CODEOWNERS · dependabot.yml · pull_request_template.md
├─ src/
│  ├─ Caudalio.Core/                # Motor reutilizable, sin UI
│  │  ├─ EtwNetworkMonitor.cs       # Sesión ETW y agregación por PID
│  │  ├─ ProcessCatalog.cs          # PID → nombre, ruta, editor
│  │  ├─ Authenticode.cs            # Firma incrustada + catálogo
│  │  ├─ InterfaceCounters.cs       # Contadores de la tarjeta física
│  │  ├─ MonitorEngine.cs           # Tick de 1 s: ETW + NIC + identidad
│  │  ├─ TrafficDatabase.cs         # Escritura del histórico SQLite
│  │  ├─ DataStore.cs               # Lectura, dispositivos, límites, CSV
│  │  ├─ SpeedTester.cs             # Latencia, descarga y subida reales
│  │  ├─ LanScanner.cs / NetBios.cs # Descubrimiento de la red local
│  │  ├─ OuiDatabase.cs             # Fabricantes MAC con caché
│  │  ├─ QosLimiter.cs              # Límites de subida con QoS
│  │  ├─ StartupRegistration.cs     # Tarea programada de inicio
│  │  ├─ UpdateChecker.cs           # Consulta de versiones en GitHub Releases
│  │  ├─ Settings.cs                # Preferencias JSON
│  │  ├─ Models.cs                  # Tipos compartidos
│  │  └─ AssemblyInfo.cs            # InternalsVisibleTo para las pruebas
│  └─ Caudalio.App/                 # Aplicación WPF
│     ├─ App.xaml / App.xaml.cs     # Arranque, UAC, bandeja y smoke
│     ├─ MainWindow.xaml            # Barra lateral + barra superior
│     ├─ ShellViewModel.cs          # Sección activa y vistas
│     ├─ LiveViewModel.cs           # Estado de «En vivo»
│     ├─ HistoryViewModel.cs        # Histórico y exportación
│     ├─ LanViewModel.cs            # Red local
│     ├─ SpeedViewModel.cs          # Test de velocidad
│     ├─ LimitsViewModel.cs         # Límites QoS
│     ├─ SettingsViewModel.cs       # Ajustes, actualizaciones y acerca de
│     ├─ Views/                     # Una vista por sección
│     ├─ Controls/TrafficChart.cs   # Gráfica en vivo
│     ├─ Controls/HistoryChart.cs   # Barras del histórico
│     ├─ Theme.xaml                 # Paleta y estilos
│     ├─ app.ico                    # Icono del ejecutable y bandeja
│     └─ app.manifest               # requireAdministrator
├─ tests/
│  └─ Caudalio.Core.Tests/          # 95 pruebas xUnit del motor
└─ prototype/
   └─ EtwProbe/                    # Prototipo congelado (fase 1)
```
