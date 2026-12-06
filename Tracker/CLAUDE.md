# lm2-tracker

> Contexto tecnico para asistentes de IA. README.md es la intro para humanos.

Check tracker + mapa en vivo para el randomizer de La-Mulana 2 (Coookie93, v2.2.4).

## Stack

| Parte | Stack | Notas |
|---|---|---|
| `../Assembly-CSharp/` | C# 7.3, net35, MonoMod sobre `Assembly-CSharp` (Unity 2017.2.2f1) | Compila contra el `mscorlib` del juego (`NoStdLib`) y el DLL **Original** |
| `tracker/` | .NET 8, ASP.NET minimal + WebSocket, Newtonsoft | Compila la logica de `../LaMulana2Randomizer/` por `<Compile Include>`, sin copias |
| `web/` | HTML/CSS/JS vanilla, sin build | Servido por `tracker/` en `localhost:5690` |
| `tools/` | Python (venv en `.venv/`: UnityPy, TypeTreeGeneratorAPI, numpy, pillow) | Extraccion de datos, instalacion, pruebas |

Ruta del juego: se detecta sola (carpeta padre del exe, si no las bibliotecas de Steam); override `LM2_GAME` o `--game`.
Para compilar el mod: `Directory.Build.props` (`-p:LaMulana2Path=`).

## Comandos

```bash
dotnet build ../LaMulana2Randomizer.sln -c Release # randomizer + mod (deja Monomod/ en ../LaMulana2Randomizer/bin/Release)
dotnet run --project tracker -- install|uninstall|status   # parchea el juego desde el vanilla, con respaldo
python tools/package.py                           # zip de release en dist/ (exe autocontenido)
dotnet run --project tracker -- serve [--open]    # servidor
dotnet run --project tracker -- selftest          # gate de la logica, correr tras tocar tracker/Logic o la logica del randomizer
.venv/Scripts/python tools/scenes/extract.py      # escenas -> data/scenes.json (lento, ~3 min)
.venv/Scripts/python tools/scenes/resolve.py      # -> data/locations.json + fields.json (exit 1 si falta ubicar algo)
.venv/Scripts/python tools/scenes/validate_exits.py      # 60/62 esperado (2 anclas en borde de celda)
.venv/Scripts/python tools/scenes/validate_locations.py
.venv/Scripts/python tools/maps/calibrate.py      # -> data/maps.json (exit 1 si una imagen no calza)
.venv/Scripts/python tools/maps/placeholders.py   # mapas de prueba para campos sin imagen
python tools/fake_bridge.py                       # simula el juego en 56790 (NO con el juego abierto)
python tools/smoke_game.py                        # lanza el juego real y verifica 56789 + 56790
```

## Contexto importante

- **Este repo es un fork** de Coookie93/LaMulana2Randomizer (v2.2.4, inactivo desde 2023). La raiz es el
  randomizer original; `Tracker/` es lo nuestro. Cambios sobre el original, todos minimos y comentados
  `lm2-tracker:`: `partial` en `Randomiser`, `TrackerBridge.cs` + 2 hooks en el mod (`L2Rando.cs`,
  `Patches/ShopScript.cs`), y csproj SDK-style (compilan con `dotnet build`, rutas en `Directory.Build.props`).
- **`dotnet build LaMulana2Randomizer.sln -c Release`** compila todo el randomizer: app WPF (net472, reference
  assemblies por NuGet, sin Developer Pack) + mod + Shared. La app copia el mod propio a `bin/Release/Monomod/`
  (antes Coookie93 lo copiaba a mano). Equivalencia verificada con AsmDiff contra el release 2.2.4: compilado
  sin optimizar da 1000/1000 miembros y solo 2 diffs de codegen de `switch` (el release se compilo en Debug).
- **Windows no distingue mayusculas**: `Tracker/` y un `tracker/` viejo son la misma carpeta. Al cambiar de rama
  desde el layout viejo quedo `tracker` en disco; se corrige renombrando por un nombre temporal.
- **El release oficial 2.2.4 se compilo con `DEV`** (trae DevUI: F10 warp, F9 flags, F7 hitbox). El fork
  mantiene `DEV` para quedar equivalente. `AsmDiff` lo verifico: solo difiere el codegen de `switch`.
- **Coordenadas**: celda = `(k, j)` de la matriz de `FieldRoomSetter` (columna = indice en `ViewProperties`
  **con nulls**, fila = indice en `ViewLines`). Coordenada de mapa = `chr(65+k)` + `j+1`. Los contenedores
  `Move Objects/B2` de las escenas usan filas desde 0: no confundir.
- **Formula del mundo a celda** (decompilada de `FieldRoomSetter.makeViewLocation`): `h = HorizontalPx/UnitPx`
  (416), `v = VirticalPx/UnitPx` (224), `x0 = setter.x - h*ViewX`, `y0 = setter.y + v*ViewY`.
- **UnityPy**: con `TypeTreeGenerator` activo deja de resolver `m_Script`. Resolver los nombres de clase
  ANTES de crear el generador (`lm2scene.Scene` ya lo hace).
- **Settings**: salen de `Seed/Spoilers.json` (foto al generar), no de `Settings.json`, que cambia si se toca la UI del rando.
- **Revisado** = el item que el seed puso ahi tiene su flag (`ItemDB` del mod) > 0. Todo ItemID del rando
  es unico salvo los progresivos (latigo 61-63, escudo 76-78), que se atribuyen por celda/campo del jugador.
  Tiendas: revisadas al abrirlas (aviso `shop` del bridge).
- `data/cache/progress-<hash>.json` es el progreso por seed (gitignored). **Borrarlo tras usar `fake_bridge`.**
- `data/scenes.json` se regenera, no se versiona.
- **Instalador** (`tracker/Install/`): parte SIEMPRE del Assembly-CSharp vanilla, reconocido por contenido
  (tiene `L2Base.L2System` y ningun tipo `LM2RandomiserMod`), buscado en Managed/, Original/, `.backup` y
  respaldos. Respaldo en `Managed/LM2Tracker-backup/` (`vanilla/` + `previous/` con manifest); `uninstall`
  deja Managed/ byte a byte como antes (probado con vanilla y con el rando original instalado a mano).
- **Open Tracker** (`TrackerBridge.OnGUI`): boton en el titulo + F6 (F7/F9/F10 DevUI, F8 vasijas, F11 rando).
  Si 5690 responde abre el navegador; si no, lanza `Tracker/LM2Tracker.exe serve --open --exit-with <pid>`
  oculto, con log en `data/tracker.log`, y se cierra solo al cerrar el juego.
- **Paquete**: el zip se descomprime en la carpeta del juego; `Seed/` va VACIA para no pisar seeds ajenos.
- Campo 29 aparece en dos escenas (level28 y level31). Se usa la primera; no tiene checks.
