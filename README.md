# Orquesta GOTY — mi ranking

Mi clasificación personal de los medleys orquestales de los GOTY, del mejor al "peor".

- `mi opinion orquesta GOTY AAAA.txt`: un archivo por año (`Juego - puesto`, `DQ` = descalificado).
- `Orquesta GOTY.exe`: la app de escritorio (modo oscuro). Lee los `.txt` de su misma carpeta y se actualiza sola al guardarlos. **Editar** abre el `.txt` de un año en el Bloc de notas; **Año nuevo** crea el del siguiente año.
- Canciones: `Celeste - 2 | https://youtu.be/…` (o `| canciones/celeste.mp3`). Remix de la orquesta del año: una línea `Remix: https://youtu.be/…`. En la app se ponen con el botón ♪ de cada juego y **Poner remix** de cada año, y se escuchan en el mini reproductor.
- `ranking.html`: la misma vista en el navegador (Chrome o Edge), con botón **Actualizar**.

## Compilar la app

Necesita el SDK de .NET 8 y WebView2 (viene con Microsoft Edge). Desde esta carpeta:

```powershell
powershell -ExecutionPolicy Bypass -File app\build.ps1
```

Deja `Orquesta GOTY.exe` junto a los `.txt`. El `.exe` no se guarda en git; se vuelve a generar con ese comando.
