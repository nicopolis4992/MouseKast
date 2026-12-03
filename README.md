# MouseKast

Muestra en pantalla las teclas que presionas y los clics del mouse, y permite hacer zoom a cualquier parte de la pantalla. Está pensado para clases, demostraciones y videos tutoriales: tus estudiantes ven exactamente qué atajo usaste y dónde hiciste clic.

## Descargar e instalar

1. Ve a **[Releases](../../releases/latest)** y descarga `MouseKast.exe`.
2. Haz doble clic en el archivo. No hay que instalar nada más.
3. MouseKast queda funcionando con un ícono junto al reloj de Windows.

> **¿Aparece "Windows protegió tu PC"?** Es normal en programas nuevos que no tienen firma digital.
> Haz clic en **Más información** → **Ejecutar de todas formas**. Solo pasa la primera vez.

Funciona en Windows 10 y 11 (64 bits). Para que se abra solo al prender el computador, activa **Iniciar con Windows** en los ajustes.

## Qué hace

- **Teclas y atajos en pantalla:** un panel muestra cada tecla o combinación (por ejemplo `Ctrl + C`) y se desvanece a los pocos segundos.
- **Clics del mouse:** muestra los clics y el scroll en el panel y dibuja un círculo de color donde haces clic (izquierdo, derecho y central tienen colores distintos).
- **Zoom estático (`Ctrl + 1`):** congela la pantalla y la amplía alrededor del cursor. La rueda del mouse cambia el nivel; `Esc` o clic derecho salen.
- **Zoom en vivo (`Ctrl + 4`):** amplía la pantalla mientras sigues trabajando: puedes hacer clic y escribir. `Ctrl + rueda` o `Ctrl + ↑ / ↓` cambian el nivel; `Ctrl + 4` otra vez sale.

## Atajos

| Atajo | Acción |
|---|---|
| `Ctrl + 1` | Zoom estático |
| `Ctrl + 4` | Zoom en vivo (entrar / salir) |
| `Ctrl + rueda` · `Ctrl + ↑ / ↓` | Cambiar el nivel del zoom en vivo |
| `Ctrl + Alt + Shift + K` | Mover el panel de teclas |
| `Ctrl + Alt + Shift + P` | Pausar / reanudar |
| `Esc` tres veces seguidas | Salida de emergencia de cualquier zoom |

Todos los atajos, colores, tamaño y posición del panel se cambian en **Ajustes** (clic derecho en el ícono junto al reloj).

## Problemas

- Ajustes guardados en `%AppData%\MouseKast\settings.json`.
- Registro de errores en `%TEMP%\MouseKast.log`. Si algo falla, envía ese archivo.

## Para desarrolladores

Requiere el SDK de .NET 10 en Windows.

```powershell
dotnet run --project src/MouseKast           # ejecutar
.\publicar.ps1                                # generar dist\MouseKast.exe (un solo archivo, sin .NET)
```
