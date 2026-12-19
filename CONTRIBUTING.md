# Contribuir a Caudalio

Gracias por tu interés. Caudalio es un proyecto pequeño y mantenido por su
autor; las contribuciones bien enfocadas son bienvenidas.

## Antes de empezar

- Abre un **issue** para discutir cambios grandes (nuevas funciones, cambios de
  arquitectura) antes de invertir tiempo en un pull request.
- Para errores de seguridad, sigue [`SECURITY.md`](SECURITY.md) y **no** uses
  un issue público.
- El idioma de la interfaz, los mensajes y la documentación principal es el
  español. El código (nombres de clases, métodos, comentarios) también está en
  español.

## Entorno

- Windows 10/11 x64.
- [SDK de .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0).
- Para generar el instalador: [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
dotnet restore Caudalio.sln
dotnet build Caudalio.sln -c Release
dotnet test tests\Caudalio.Core.Tests\Caudalio.Core.Tests.csproj -c Release
```

Para publicar y empaquetar todo (pruebas + ejecutable + ZIP + instalador +
hashes) usa:

```powershell
./scripts/build.ps1 -Installer
```

## Qué se espera de un pull request

1. La solución compila en `Release` sin advertencias nuevas.
2. Todas las pruebas pasan y, si añades lógica en `Caudalio.Core`, incluyes
   pruebas unitarias en `tests/Caudalio.Core.Tests`.
3. Los textos visibles para el usuario están en español y respetan el estilo
   existente (sin prometer funciones que dependan de un driver WFP firmado).
4. Si cambias la interfaz, adjunta una captura generada con
   `Caudalio.exe --smoke-ui <carpeta>`.
5. No se suben binarios, certificados ni secretos: `.gitignore` ya excluye
   `dist/*.exe`, `*.pfx` y los datos locales.
6. Actualiza `CHANGELOG.md` si el cambio es relevante para el usuario.

## Estilo

- C# con `Nullable` e `ImplicitUsings` activados.
- WPF con MVVM ligero (view models con `INotifyPropertyChanged`).
- Sin dependencias nuevas salvo que estén justificadas; el ejecutable debe
  seguir siendo autocontenido y ligero.
- Nada de telemetría ni llamadas externas ocultas: solo las documentadas
  (speed.cloudflare.com, GitHub Releases y la descarga de prefijos OUI).

## Licencia de las contribuciones

Al enviar un pull request aceptas que tu contribución se publique bajo la
licencia AGPL-3.0 del proyecto, salvo que se acuerde otra cosa por escrito.
