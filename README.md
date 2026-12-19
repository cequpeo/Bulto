# Bulto

App chica para Windows que muestra qué ocupa espacio en el disco. Cada carpeta o archivo es un cuadrado: cuanto más grande, más ocupa.

![Mapa de un disco](captura.png)

![Una carpeta con fotos](captura-fotos.png)

*Las capturas usan datos inventados.*

## Cómo se usa

1. Descargá `Bulto.exe` y abrilo con doble clic. No hay que instalar nada.
2. Elegí un disco o una carpeta.
3. Clic en una carpeta para entrar. Para volver: la flecha, `Esc` o el botón de atrás del mouse.
4. Al costado está la lista de lo que hay en esa carpeta, de mayor a menor, con la foto de cada archivo si la tiene. Podés entrar y marcar desde ahí también.
5. Clic derecho en cualquier cuadrado para abrir su ubicación o marcarlo para borrar. Las fotos, los videos y los documentos comunes también se pueden abrir desde ahí.
6. Con algo marcado, **Revisar y borrar** te muestra qué es y cuánto pesa antes de mandarlo a la Papelera.

Como el programa no está firmado, Windows puede mostrar un aviso la primera vez que lo abrís.

## Ideas para liberar espacio

Arriba hay tres listas. Nada se marca solo.

- **Más pesados:** los archivos más grandes que se pueden borrar. Los que Bulto reconoce como de juegos o programas no aparecen, porque sacarles uno los rompe. Puede no reconocer alguno: mirá la ruta antes de borrar.
- **Repetidos:** archivos de más de 1 MB con el contenido exactamente igual. Compara el contenido entero, no el nombre. Tampoco mira los juegos y programas que reconoce. Antes de borrar una copia comprueba que la otra siga ahí.
- **Temporales y restos:** temporales que nadie tocó en una semana, informes de errores, descargas sin terminar e instaladores viejos.

Las fotos, los videos y los PDF se ven en miniatura si Windows puede hacerla, y los programas con su ícono. Al pasar el mouse se ven más grandes.

## Sobre el borrado

- Solo borra lo que marcás y confirmás, y siempre a la Papelera. El espacio se libera cuando la vaciás.
- También podés vaciar la Papelera desde Bulto. Es lo único que borra para siempre: vacía todo lo que haya en la Papelera de la PC, y antes te pregunta.
- Si algo no entra en la Papelera, o haría que Windows tire lo más viejo para hacer lugar, avisa y no lo borra.
- No deja borrar las carpetas de Windows, las del sistema ni las de programas que Windows tiene como instalados. Esos se desinstalan.
- Si una carpeta cambió desde el análisis, o no se pudo leer entera, tampoco la borra.

## Cómo cuenta

- Muestra lo que cada archivo ocupa de verdad en el disco, no el tamaño que dice tener. Los archivos de OneDrive que están solo en la nube no suman.
- Un archivo que figura en varias carpetas se cuenta una sola vez, y no sigue accesos a otras carpetas.
- Lo que Windows no deja leer aparece como "no se pudo leer", sin inventar un tamaño.
- En un disco entero compara su total con el de Windows y explica la diferencia.

## Qué no hace

- No acelera la PC ni lo promete.
- No usa internet, no pide permisos de administrador y no queda abierta cuando la cerrás.

La configuración queda en `%APPDATA%\Bulto\config.txt`.

## Qué necesita

Windows 10 (versión 1607 o posterior) u 11, de 64 bits. Se probó en Windows 11.

## Compilar

Usa el compilador que ya trae Windows:

```powershell
.\build.ps1
```

También compila `build\Tests.exe`, que prueba todo con una carpeta propia y después la borra.