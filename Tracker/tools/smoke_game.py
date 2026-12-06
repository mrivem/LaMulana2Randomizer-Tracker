"""Prueba de humo con el juego real: lanza La-Mulana 2, espera los puertos del mod y lee el hello.

  python tools/smoke_game.py [segundos_de_escucha]

Exit 0 si: el tracker original (56789) acepta conexion y el bridge (56790) manda hello.
Deja el juego cerrado al terminar SOLO si lo abrio este script.
Con segundos_de_escucha > 0, imprime los mensajes del bridge durante ese tiempo (util con una
partida cargada para ver pos/items).
"""
import json, os, socket, subprocess, sys, time

GAME = os.environ.get("LM2_GAME", r"D:\Steam\steamapps\common\La-Mulana 2")


def running():
    out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq LaMulana2.exe"], capture_output=True, text=True).stdout
    return "LaMulana2.exe" in out


def wait_port(port, timeout):
    end = time.time() + timeout
    while time.time() < end:
        try:
            return socket.create_connection(("127.0.0.1", port), timeout=2)
        except OSError:
            time.sleep(1)
    return None


def main():
    listen = float(sys.argv[1]) if len(sys.argv) > 1 else 0
    launched = False
    if not running():
        subprocess.Popen([os.path.join(GAME, "LaMulana2.exe")], cwd=GAME)
        launched = True
        print("juego lanzado")
    ok = True
    try:
        s1 = wait_port(56789, 120)
        print("56789 tracker original:", "OK" if s1 else "NO RESPONDE")
        ok &= s1 is not None
        s2 = wait_port(56790, 30)
        print("56790 bridge:", "OK" if s2 else "NO RESPONDE")
        ok &= s2 is not None
        if s2:
            s2.settimeout(5)
            buf = b""
            end = time.time() + max(5, listen)
            got_hello = False
            while time.time() < end:
                try:
                    chunk = s2.recv(65536)
                except socket.timeout:
                    continue
                if not chunk:
                    break
                buf += chunk
                while b"\n" in buf:
                    line, buf = buf.split(b"\n", 1)
                    msg = json.loads(line)
                    got_hello |= msg.get("t") == "hello"
                    shown = dict(msg)
                    if "ids" in shown:
                        shown["ids"] = f"{len(msg['ids'])} items"
                    print("  <-", shown)
                if got_hello and listen == 0:
                    break
            print("hello:", "OK" if got_hello else "NO LLEGO")
            ok &= got_hello
    finally:
        if launched:
            # Cierre ordenado (WM_CLOSE). Un /F durante el primer arranque deja Config/ a medio
            # crear y el juego se cuelga en el siguiente inicio (dialogo errC1 que revienta).
            subprocess.run(["taskkill", "/IM", "LaMulana2.exe"], capture_output=True)
            for _ in range(20):
                if not running():
                    break
                time.sleep(1)
            else:
                subprocess.run(["taskkill", "/IM", "LaMulana2.exe", "/F"], capture_output=True)
            print("juego cerrado")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
