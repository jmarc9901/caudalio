using System.Runtime.CompilerServices;

// La suite de pruebas accede a funciones internas puras (análisis de ARP, OUI, NBSTAT...).
[assembly: InternalsVisibleTo("Caudalio.Core.Tests")]
