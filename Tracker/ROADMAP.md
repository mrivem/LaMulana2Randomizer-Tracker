# Roadmap

## En Progreso

- [ ] **Validacion en vivo con partida cargada** (90%): el mod se probo con el juego real (puertos y hello),
  y el resto con `fake_bridge` + selftest. Falta jugar 2 minutos con el tracker abierto y confirmar:
  - el punto del jugador cae donde estas, incluida la altura dentro de la celda
  - abrir un cofre lo pone verde en menos de 1 s
  - abrir una tienda pone sus 3 slots en verde
  - al cambiar de zona, la lista y el mapa siguen

## Distribucion publica (plan, 6-dic-2026)

- [x] Fork publico `mrivem/LaMulana2Randomizer` (autor inactivo desde 2023, sin respuesta): historial original
  intacto, aviso de fork no oficial en el README, credito completo.
- [x] csproj de la app WPF en formato SDK: toda la solucion compila con `dotnet build`, y el mod con bridge
  sale en `Monomod/` del build.
- [ ] Mapas propios: reemplazar las 15 imagenes de origen externo por mapas armados con `capture.py`.
- [ ] Empaquetado: `LM2Tracker.exe` self-contained single-file (.NET 8 win-x64) + web/data/maps, en una
  carpeta que va junto a `LaMulana2Randomizer/` (detecta las rutas sola).
- [ ] Instalador en el mismo exe (`--install` / `--uninstall`): port de `install_mod.py` a C#, sin Python.
- [ ] Boton "Open Tracker" en la pantalla de titulo (OnGUI del mod) + hotkey: abre el navegador si el
  tracker ya corre; si no, lo lanza con `--open`.
- [ ] Release en GitHub (zip). Push y publicacion los hace el usuario.
- [ ] Fase 2: modo vanilla (sin randomizer): seed sintetizado con los items originales + build del mod
  solo-tracker.

## Planificado

- [ ] Imagenes reales para los 16 campos con placeholder (prioridad: Village of Departure, Gate of Guidance)
- [ ] Iconos de guardianes y minibosses en el mapa (las posiciones se pueden sacar de las escenas igual que los checks)
- [ ] Modo "solo hint": esconder los checks bloqueados del mapa

## Backlog

- [ ] Proveedor NWA para EmoTracker: el bridge podria exponer los flags como memoria virtual y servir a un
  pack de EmoTracker. Tendria que portar la logica a Lua, justo lo que este diseno evita.
- [ ] Desambiguar el campo 29 (dos escenas con el mismo fieldId) usando `scene`
- [ ] Soportar entrance rando en la UI: mostrar a donde lleva cada puerta ya cruzada

## Completado

<!-- mover a CHANGELOG al cerrar version -->

---

> Ultima actualizacion: 2026-12-06
