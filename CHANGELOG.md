# Historial de cambios

El formato sigue [Keep a Changelog](https://keepachangelog.com/es/1.1.0/) y el
versionado usa [Versionado Semántico](https://semver.org/lang/es/).

## [1.0.1] - 2026-12-20

Revisión de seguridad y robustez posterior a la primera publicación.

### Corregido

- Las llamadas a QoS pasan el nombre, la ruta y la velocidad mediante variables
  de entorno en lugar de interpolarlos en el script de PowerShell. Una ruta con
  comillas tipográficas ya no rompe el comando ni permite inyectar código.
- La versión se lee del ensamblado y se define solo en `Directory.Build.props`;
  la barra lateral, «Acerca de», el instalador y el workflow de release dejan de
  duplicar el número de versión.
- La exportación CSV escapa separadores, comillas y prefijos de fórmula para
  evitar columnas desplazadas e inyección de fórmulas en Excel.
- El borrado del histórico ejecuta `VACUUM` dentro del bloqueo de la conexión
  SQLite para no competir con otras consultas.
- Un fallo al escribir en disco ya no impide publicar la muestra en la vista en
  vivo, y dos ticks con la misma marca de tiempo actualizan la fila del histórico
  en lugar de provocar un error.
- El histórico y el test de velocidad descartan respuestas obsoletas al cambiar
  de rango durante una carga o al cancelar un test.
- La evidencia del prototipo ya no incluye el nombre del equipo ni la ruta local.

### Pruebas

- La suite pasa de 91 a 95 pruebas: scripts de QoS sin interpolación, CSV con
  caracteres especiales y ticks con marca de tiempo repetida.

## [1.0.0] - 2026-12-19

Primera versión pública de **Caudalio**.

### Añadido

- Monitor en vivo por proceso mediante ETW del kernel de Windows
  (`Microsoft-Windows-Kernel-Network`) con totales reales de la tarjeta de red,
  loopback separado y cobertura ETW visible.
- Identidad completa de cada aplicación: nombre, ruta, editor y firma digital
  (Authenticode incrustada o catálogo de Windows).
- Histórico en SQLite con retención configurable (3 a 365 días), gráfica por
  intervalos, ranking por aplicación y exportación a CSV.
- Test de velocidad de la línea: latencia, jitter, bajada y subida reales con
  historial de resultados y URLs configurables.
- Descubrimiento de la red local: barrido de la subred, tabla ARP, fabricante
  por OUI, nombre por DNS inverso y NetBIOS, tipo de dispositivo y estado.
- Límites de subida por aplicación usando QoS de Windows
  (`New-NetQosPolicy` + `ThrottleRate`), con persistencia y reaplicación al
  arrancar.
- Bandeja del sistema: minimizar a bandeja, cerrar a bandeja manteniendo la
  captura y salida explícita desde el menú.
- Inicio con Windows mediante tarea programada elevada (sin UAC en cada sesión).
- Comprobación de actualizaciones contra GitHub Releases desde Ajustes.
- Instalador (Inno Setup) y versión portable autocontenida win-x64.
- Modos de diagnóstico sin ventana: `--smoke`, `--smoke-ui`, `--smoke-speed`,
  `--smoke-lan`, `--smoke-qos`, `--smoke-history`, `--smoke-startup`,
  `--smoke-update`.
- Suite de 91 pruebas unitarias para el motor (`Caudalio.Core.Tests`),
  integración continua en GitHub Actions y publicación automática de releases.
- Interfaz oscura en español con seis secciones: En vivo, Histórico, Red local,
  Velocidad, Límites y Ajustes.

### Limitaciones conocidas

- Los límites de subida con QoS de Windows solo afectan al tráfico saliente.
  Limitar la descarga o redirigir tráfico por proceso exige un driver WFP
  firmado, que no está incluido.
- El tráfico por dispositivo de la red local requiere acceso al router
  (SNMP o API) y no se muestra desde el PC.
- La captura se interrumpe si el usuario sale desde la bandeja o apaga el
  equipo; no hay servicio Windows todavía.
- El ejecutable no está firmado con un certificado comercial.

[1.0.1]: https://github.com/jmarc9901/caudalio/releases/tag/v1.0.1
[1.0.0]: https://github.com/jmarc9901/caudalio/releases/tag/v1.0.0
