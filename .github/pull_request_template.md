## Resumen

<!-- Qué cambia y por qué. -->

## Tipo de cambio

- [ ] Corrección de error
- [ ] Nueva función
- [ ] Mejora de rendimiento o refactorización
- [ ] Documentación o empaquetado
- [ ] Seguridad

## Comprobaciones

- [ ] `dotnet build Caudalio.sln -c Release` sin advertencias nuevas
- [ ] `dotnet test tests\Caudalio.Core.Tests\Caudalio.Core.Tests.csproj -c Release` en verde
- [ ] Pruebas nuevas si cambió lógica de `Caudalio.Core`
- [ ] Captura de `--smoke-ui` si cambió la interfaz
- [ ] `CHANGELOG.md` actualizado si afecta al usuario
- [ ] Sin binarios, certificados ni secretos en el diff

## Notas

<!-- Limitaciones, decisiones técnicas o capturas. -->
