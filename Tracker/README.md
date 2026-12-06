# LM2 Check Tracker

Check tracker con mapa en vivo para el [randomizer de La-Mulana 2](https://github.com/Coookie93/LaMulana2Randomizer).
Lista los 196 checks del seed por zona, con su coordenada de ajedrez (`C-4`), y los pinta:

| Color | Significa |
|---|---|
| Verde | revisado |
| Blanco | alcanzable con lo que tienes |
| Gris | bloqueado |

Se marcan solos mientras juegas. La lista y el mapa siguen la zona en la que estas.

## Uso

1. Genera el seed con el randomizer, como siempre.
2. Instala el mod del tracker (una vez, y cada vez que se actualice el mod), con el juego cerrado:
   ```
   python tools/install_mod.py
   ```
3. Abre el tracker: doble click en `lm2-tracker.cmd`. Compila, levanta `http://localhost:5690` y abre el navegador.
4. Juega. Arriba a la izquierda dice si el juego esta conectado.

Para volver al mod oficial: `python tools/install_mod.py --restore`, o "Verificar integridad" en Steam y reinstalar el randomizer.

### En la UI

- La **coordenada** de cada check (`B-4`) muestra ese punto en el mapa.
- El **cuadrado** de la derecha marca o desmarca un check a mano. Un segundo click borra la marca manual y vuelve a lo que diga el juego.
- **Seguir jugador**: el mapa cambia solo de zona. Si eliges otra zona en las pestanas, se desactiva hasta que lo vuelvas a activar.
- Una **tienda** cuenta como revisada al abrirla: ya viste lo que vende. Una progresion comprada cuenta para la logica solo si la compraste.
- Los **eventos** (guardianes, minibosses, puzzles) se dan por hechos cuando son alcanzables: es la semantica "en logica".

## Como funciona

```
juego + fork del mod --TCP 56790--> servicio .NET 8 --WebSocket--> navegador
   (posicion, items, tiendas)        (logica del randomizer     (lista + mapa)
                                      sobre el seed real)
```

- **`../Assembly-CSharp/`**: el mod del randomizer. Suma `TrackerBridge` (puerto 56790) sin tocar el tracker original (56789).
- **`tracker/`**: reconstruye el seed (`seed.lm2r` + settings del spoiler) con la logica del randomizer **compilada desde el codigo del randomizer de este repo**, sin portarla. Asi lo alcanzable coincide con lo que el generador garantiza.
- **`data/`**: posicion de cada check, extraida de las escenas del juego (`tools/scenes/`) y validada contra las salidas del randomizer y los mapas.
- **`maps/`**: imagenes por zona. `maps/generated/` son placeholders con la grilla real para las zonas sin imagen.

### Agregar una imagen de mapa

Copiala a `maps/`, agrega su nombre y su campo a `FILES` en `tools/maps/calibrate.py` y corre:

```
.venv/Scripts/python tools/maps/calibrate.py
```

La calibracion detecta la grilla y la valida celda por celda contra el juego. Si no calza, falla.

## Verificacion

```
dotnet run --project tracker -- selftest     # replay vs spoiler, playthrough por esferas, AllAccessible
python tools/install_mod.py --check          # compila + parchea + verifica sin tocar el juego
python tools/smoke_game.py                   # lanza el juego y verifica los dos puertos del mod
python tools/fake_bridge.py                  # simula el juego recorriendo el seed (con el tracker abierto)
```
