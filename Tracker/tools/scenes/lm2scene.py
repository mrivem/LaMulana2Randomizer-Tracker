"""Lector de escenas de La-Mulana 2 (Unity 2017.2) con UnityPy.

Los MonoBehaviour no traen typetree embebido: se generan desde los assemblies del juego
(TypeTreeGeneratorAPI). Ojo: con el generador activo UnityPy deja de resolver m_Script,
asi que los nombres de clase se resuelven ANTES de crearlo.
"""
import os, UnityPy
from UnityPy.helpers.TypeTreeGenerator import TypeTreeGenerator

GAME = os.environ.get("LM2_GAME", r"D:\Steam\steamapps\common\La-Mulana 2")
DATA = os.path.join(GAME, "LaMulana2_Data")
_gen = None

def _generator():
    global _gen
    if _gen is None:
        _gen = TypeTreeGenerator("2017.2.2f1")
        _gen.load_local_game(GAME)
    return _gen

class Scene:
    def __init__(self, level):
        self.level = level
        self.env = UnityPy.load(os.path.join(DATA, f"level{level}"))
        self.objs = {o.path_id: o for o in self.env.objects}
        self.cls = {}
        for o in self.env.objects:
            if o.type.name == "MonoBehaviour":
                try:
                    s = o.read(check_read=False).m_Script.read()
                    self.cls[o.path_id] = (s.m_AssemblyName, s.m_ClassName)
                except Exception:
                    pass
        self._nodes = {}
        self._tt = {}

    def of(self, classname):
        return [pid for pid, (_, c) in self.cls.items() if c == classname]

    def mb(self, pid):
        """typetree (dict) de un MonoBehaviour"""
        if pid not in self._tt:
            asm, c = self.cls[pid]
            key = (asm, c)
            if key not in self._nodes:
                self._nodes[key] = _generator().get_nodes_up(asm, c)
            self._tt[pid] = self.objs[pid].read_typetree(self._nodes[key])
        return self._tt[pid]

    def tree(self, pid):
        return self.objs[pid].read_typetree()

    def go_of(self, pid):
        return self.mb(pid)["m_GameObject"]["m_PathID"]

    def transform_of_go(self, go_pid):
        go = self.tree(go_pid)
        for c in go["m_Component"]:
            p = c["component"]["m_PathID"]
            if self.objs[p].type.name in ("Transform", "RectTransform"):
                return p
        return None

    def name_of_go(self, go_pid):
        return self.tree(go_pid)["m_Name"]

    def world_pos(self, go_pid):
        """Posicion global de un GameObject: compone m_LocalPosition de la raiz a la hoja con
        la escala acumulada. Ignora rotacion (la jerarquia de escena de LM2 no rota)."""
        t = self.transform_of_go(go_pid)
        chain = []
        while t:
            tr = self.tree(t)
            chain.append(tr)
            t = tr["m_Father"]["m_PathID"] or None
        x = y = 0.0
        sx = sy = 1.0
        for tr in reversed(chain):
            lp, ls = tr["m_LocalPosition"], tr["m_LocalScale"]
            x += sx * lp["x"]
            y += sy * lp["y"]
            sx *= ls["x"]
            sy *= ls["y"]
        return x, y

    def path_of_go(self, go_pid):
        t = self.transform_of_go(go_pid)
        names = []
        while t:
            tr = self.tree(t)
            names.append(self.name_of_go(tr["m_GameObject"]["m_PathID"]))
            t = tr["m_Father"]["m_PathID"] or None
        return "/".join(reversed(names))
