# Seguridad de Caudalio

## Versiones soportadas

Solo la última versión publicada en
[GitHub Releases](https://github.com/jmarc9901/caudalio/releases) recibe
correcciones de seguridad.

| Versión | Soporte |
|---|---|
| 1.x | Sí |

## Cómo informar de una vulnerabilidad

**No abras un issue público** para vulnerabilidades sin corregir.

Usa la función **Report a vulnerability** (informe privado) en la pestaña
*Security* del repositorio:
<https://github.com/jmarc9901/caudalio/security/advisories/new>

Incluye, si es posible:

- Descripción del problema y su impacto.
- Pasos para reproducirlo (versión de Windows, versión de Caudalio).
- Prueba de concepto o captura del `app.log` si aplica.
- Mitigación sugerida.

El autor (Juan Marcos Bravo Medina - JMarc) intentará confirmar la recepción y
publicar una corrección en un plazo razonable. La divulgación se coordinará en
el aviso de seguridad.

## Alcance

Caudalio se ejecuta con permisos de administrador porque la sesión ETW del
kernel lo exige. Se consideran vulnerabilidades, entre otras:

- Ejecución de código o elevación de privilegios a través de la interfaz, la
  captura ETW, la lectura de la tabla ARP, la consulta NetBIOS, el histórico
  SQLite, los ajustes o los argumentos de línea de comandos.
- Inyección de comandos en las llamadas a PowerShell de QoS
  (`New-NetQosPolicy` / `Remove-NetQosPolicy`) o en la tarea programada.
- Exposición de datos locales (histórico, rutas de procesos) a otros usuarios
  o a la red.
- Manipulación de las actualizaciones: la comprobación de versiones solo lee la
  API pública de GitHub y abre el navegador; no descarga ni ejecuta binarios.

Quedan fuera del alcance los avisos de SmartScreen mientras el ejecutable no
esté firmado con un certificado comercial, y los fallos de terceros (Windows,
.NET, SQLite, Cloudflare).

## Buenas prácticas para usuarios

- Descarga Caudalio únicamente desde
  <https://github.com/jmarc9901/caudalio/releases>.
- Verifica el hash SHA-256 publicado en `SHA256SUMS.txt`.
- No compartas tu carpeta `%LOCALAPPDATA%\Caudalio` sin revisarla: contiene
  rutas de procesos y actividad de red de tu equipo.
