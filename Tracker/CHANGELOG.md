# Changelog

Formato basado en [Keep a Changelog](https://keepachangelog.com/).

## [Unreleased]

### Added
- Fork del mod del randomizer 2.2.4 compilable con el SDK moderno; `TrackerBridge` en 127.0.0.1:56790
  (posicion, items por flag, tiendas abiertas). El tracker original (56789) sigue funcionando.
- Extraccion de la posicion de los 196 checks desde las escenas del juego (UnityPy), validada contra
  60/62 salidas con coordenada y contra las 15 imagenes de mapa, celda por celda.
- Servicio .NET 8 que reconstruye el seed con la logica upstream; selftest contra el spoiler
  (202/202 items, 28 esferas de playthrough, AllAccessible).
- UI web: lista por zona con coordenada y estado verde/blanco/gris, mapa en vivo con el jugador,
  autoscroll y seguimiento de zona, marcas manuales, filtros, layout para celular.
- Mapas de prueba generados para los 16 campos sin imagen.
- Herramientas: `install_mod.py` (con respaldo y `--restore`), `smoke_game.py`, `fake_bridge.py`, `AsmDiff`.
