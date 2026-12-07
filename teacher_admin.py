import os
import sys
import json
import time
import queue
import ctypes
import struct
import socket
import tempfile
import threading
import subprocess
import urllib.request
from io import BytesIO
import tkinter as tk
from tkinter import filedialog, messagebox

import mss
import customtkinter as ctk
from PIL import Image, ImageTk

if sys.platform == "win32":
    try:
        ctypes.windll.user32.SetProcessDPIAware()
    except Exception:
        pass

APP_VERSION = "1.4.0"
DEFAULT_GITHUB_REPO = "V-LST/-Classroom-PC-manager-"

UDP_PORT = 55555
TCP_PORT = 55556
TEACHER_REV_PORT = 55557
RESAMPLE_FILTER = getattr(Image, "Resampling", Image).BILINEAR


def get_app_dir():
    if getattr(sys, "frozen", False):
        return os.path.dirname(sys.executable)
    return os.path.dirname(os.path.abspath(__file__))


def tune_socket(sock: socket.socket):
    try:
        sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 262144)
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_SNDBUF, 262144)
    except Exception:
        pass


def get_local_ips():
    ips = []
    try:
        for info in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET):
            ip = info[4][0]
            if not ip.startswith("127.") and ip not in ips:
                ips.append(ip)
    except Exception:
        pass
    return ips


def send_packet(sock, ptype: bytes, data: bytes):
    header = struct.pack(">I", len(data) + 1) + ptype
    sock.sendall(header + data)


def recv_exact(sock, n: int):
    buf = bytearray()
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            return None
        buf.extend(chunk)
    return bytes(buf)


def recv_packet(sock):
    raw_len = recv_exact(sock, 4)
    if not raw_len:
        return None, None
    total_len = struct.unpack(">I", raw_len)[0]
    payload = recv_exact(sock, total_len)
    if not payload:
        return None, None
    return payload[:1], payload[1:]


def parse_ver(v: str):
    v = v.strip().lstrip("vV")
    parts = []
    for p in v.split("."):
        num = "".join(ch for ch in p if ch.isdigit())
        parts.append(int(num) if num else 0)
    return tuple(parts)


class RemotePC:
    def __init__(self, ip: str, name: str = "PC", logger=None):
        self.ip = ip
        self.name = name
        self.bind_ip = None
        self.logger = logger
        self.sock = None
        self.connected = False
        self.connecting = False
        self.locked = False
        self.demo = False
        self.send_lock = threading.Lock()
        self.conn_lock = threading.Lock()
        self.latest_frame = None
        self.frame_dirty = False
        self.got_first_frame = False
        self.thumb_photo = None
        self.selected_var = ctk.BooleanVar(value=True)
        self.visible_var = ctk.BooleanVar(value=True)
        self.last_error = None

        self.card_frame = None
        self.status_lbl = None
        self.preview_lbl = None
        self.side_status_lbl = None

    def log(self, msg: str):
        if self.logger:
            self.logger(msg)

    def attach_socket(self, sock: socket.socket, label: str, on_status_change=None):
        tune_socket(sock)
        with self.conn_lock:
            if self.connected:
                try:
                    sock.close()
                except Exception:
                    pass
                return False
            self.sock = sock
            self.connected = True
            self.connecting = False
            self.last_error = None
            self.got_first_frame = False
        self.log(f"{label}: УСПЕШНО подключено к {self.name} ({self.ip})!")
        if on_status_change:
            on_status_change()
        threading.Thread(
            target=self.recv_loop,
            args=(sock, on_status_change),
            daemon=True
        ).start()
        return True

    def connect(self, on_status_change=None, verbose: bool = False):
        if self.connected or self.connecting:
            return
        self.connecting = True

        def worker():
            s = None
            try:
                if verbose or self.last_error is None:
                    via = f" (через {self.bind_ip})" if self.bind_ip else ""
                    self.log(f"TCP: подключение к {self.ip}:{TCP_PORT}{via}...")
                s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
                tune_socket(s)
                if self.bind_ip:
                    try:
                        s.bind((self.bind_ip, 0))
                    except Exception:
                        pass
                s.settimeout(2.5)
                s.connect((self.ip, TCP_PORT))
                s.settimeout(None)
                if not self.attach_socket(s, "TCP", on_status_change):
                    return
            except Exception as e:
                err_str = str(e)
                if verbose or err_str != self.last_error:
                    self.last_error = err_str
                    self.log(f"TCP ({self.ip}:{TCP_PORT}): {err_str}")
                self.connecting = False
                if s:
                    try:
                        s.close()
                    except Exception:
                        pass
                if on_status_change:
                    on_status_change()

        threading.Thread(target=worker, daemon=True).start()

    def recv_loop(self, current_sock: socket.socket, on_status_change=None):
        err_msg = "соединение закрыто удалённой стороной"
        while self.connected and self.sock is current_sock:
            try:
                ptype, payload = recv_packet(current_sock)
                if ptype is None:
                    break
                if ptype == b"F":
                    self.latest_frame = payload
                    self.frame_dirty = True
                    if not self.got_first_frame:
                        self.got_first_frame = True
                        self.log(f"Видеопоток: получен первый кадр от {self.ip} ({len(payload)} байт)")
            except Exception as e:
                err_msg = str(e)
                break
        if self.sock is current_sock:
            self.log(f"TCP разрыв связи с {self.ip}: {err_msg}")
            self.disconnect()
        if on_status_change:
            on_status_change()

    def disconnect(self):
        with self.conn_lock:
            self.connected = False
            self.connecting = False
            self.demo = False
            if self.sock:
                try:
                    self.sock.close()
                except Exception:
                    pass
                self.sock = None

    def send_cmd(self, cmd: dict):
        if not self.connected or not self.sock:
            return False
        try:
            data = json.dumps(cmd).encode("utf-8")
            with self.send_lock:
                send_packet(self.sock, b"C", data)
            return True
        except Exception as e:
            self.log(f"Ошибка отправки команды на {self.ip}: {e}")
            self.disconnect()
            return False

    def send_raw(self, ptype: bytes, data: bytes):
        if not self.connected or not self.sock:
            return False
        try:
            with self.send_lock:
                send_packet(self.sock, ptype, data)
            return True
        except Exception as e:
            self.log(f"Ошибка отправки данных на {self.ip}: {e}")
            self.disconnect()
            return False


class VeyonCloneApp:
    def __init__(self):
        ctk.set_appearance_mode("Dark")
        ctk.set_default_color_theme("blue")

        self.root = ctk.CTk()
        self.root.title(f"LAN Master Pro v{APP_VERSION} — Управление сетью")
        self.root.geometry("1260x820")
        self.root.minsize(960, 650)

        self.app_dir = get_app_dir()
        self.config_path = os.path.join(self.app_dir, "computers.json")
        self.settings_path = os.path.join(self.app_dir, "settings.json")
        self.screenshots_dir = os.path.join(self.app_dir, "Screenshots")

        self.pcs: dict[str, RemotePC] = {}
        self.full_pc: RemotePC | None = None
        self.full_photo = None
        self.img_box = (0, 0, 1, 1)
        self.last_move_time = 0.0

        self.demo_running = False
        self.demo_stop_event = threading.Event()
        self.grid_cols = 3

        self.log_queue = queue.Queue()
        self.log_visible = False
        self.left_visible = True

        self.build_ui()
        self.log(f"Программа v{APP_VERSION} запущена. Локальные IP: {', '.join(get_local_ips()) or 'не найдены'}")
        threading.Thread(target=self.reverse_tcp_server, daemon=True).start()
        self.load_computers()

        self.root.after(45, self.refresh_thumbnails)
        self.root.after(16, self.refresh_fullscreen)
        self.root.after(100, self.flush_logs)
        self.root.after(5000, self.auto_reconnect_loop)
        self.root.protocol("WM_DELETE_WINDOW", self.on_close)

    def log(self, msg: str):
        self.log_queue.put(f"[{time.strftime('%H:%M:%S')}] {msg}")

    def flush_logs(self):
        while not self.log_queue.empty():
            line = self.log_queue.get()
            self.log_box.configure(state=tk.NORMAL)
            self.log_box.insert(tk.END, line + "\n")
            self.log_box.see(tk.END)
            self.log_box.configure(state=tk.DISABLED)
        self.root.after(100, self.flush_logs)

    def copy_log(self):
        txt = self.log_box.get("1.0", tk.END)
        self.root.clipboard_clear()
        self.root.clipboard_append(txt)
        messagebox.showinfo("Лог скопирован", "Проверочный лог скопирован в буфер обмена!")

    def clear_log(self):
        self.log_box.configure(state=tk.NORMAL)
        self.log_box.delete("1.0", tk.END)
        self.log_box.configure(state=tk.DISABLED)

    def toggle_log_panel(self):
        if self.log_visible:
            self.log_container.pack_forget()
            self.log_visible = False
        else:
            self.log_container.pack(side=tk.BOTTOM, fill=tk.X, padx=10, pady=(4, 4), before=self.status_bar)
            self.log_visible = True

    def toggle_left_panel(self):
        if self.left_visible:
            self.left_panel.pack_forget()
            self.left_visible = False
            self.left_toggle_btn.configure(text="▶ Окна")
        else:
            self.left_panel.pack(side=tk.LEFT, fill=tk.Y, padx=(0, 8), before=self.main_container)
            self.left_visible = True
            self.left_toggle_btn.configure(text="◀ Окна")

    # ---------- Обновление через GitHub ----------
    def get_saved_repo(self):
        if os.path.exists(self.settings_path):
            try:
                with open(self.settings_path, "r", encoding="utf-8") as f:
                    return json.load(f).get("github_repo", DEFAULT_GITHUB_REPO)
            except Exception:
                pass
        return DEFAULT_GITHUB_REPO

    def save_repo(self, repo: str):
        try:
            with open(self.settings_path, "w", encoding="utf-8") as f:
                json.dump({"github_repo": repo}, f, ensure_ascii=False, indent=2)
        except Exception:
            pass

    def check_github_update(self):
        repo = (self.get_saved_repo() or DEFAULT_GITHUB_REPO).strip()
        if "/" not in repo:
            repo = self.ask_text_dialog(
                "Обновление через GitHub",
                "Введите репозиторий GitHub (имя_пользователя/репозиторий):",
                DEFAULT_GITHUB_REPO
            )
            if not repo or "/" not in repo.strip():
                return
            repo = repo.strip()
            self.save_repo(repo)

        self.set_status(f"Проверка обновлений на GitHub ({repo})...")
        self.log(f"GitHub: проверка {repo}...")

        def worker():
            try:
                url = f"https://api.github.com/repos/{repo}/releases/latest"
                req = urllib.request.Request(url, headers={"User-Agent": "LANMasterUpdater"})
                with urllib.request.urlopen(req, timeout=8) as resp:
                    data = json.loads(resp.read().decode("utf-8"))

                tag = data.get("tag_name", "0.0.0")
                notes = data.get("body", "")
                if parse_ver(tag) <= parse_ver(APP_VERSION):
                    self.set_status(f"Актуальная версия ({APP_VERSION})")
                    self.root.after(0, lambda: messagebox.showinfo(
                        "Обновлений нет", f"У вас уже установлена последняя версия v{APP_VERSION}."
                    ))
                    return

                asset_url = None
                for a in data.get("assets", []):
                    if a.get("name", "").lower() == "teacher_admin.exe":
                        asset_url = a.get("browser_download_url")
                        break

                if not asset_url:
                    self.root.after(0, lambda: messagebox.showwarning(
                        "Файл не найден",
                        f"Найден релиз {tag}, но к нему не прикреплён teacher_admin.exe."
                    ))
                    return

                def prompt_install():
                    msg = f"Доступна новая версия: {tag} (сейчас v{APP_VERSION}).\n"
                    if notes:
                        msg += f"\nЧто нового:\n{notes[:300]}\n"
                    msg += "\nСкачать и перезапустить программу сейчас?"
                    if messagebox.askyesno("Обновление найдено", msg):
                        self.download_and_replace(asset_url)

                self.root.after(0, prompt_install)
            except Exception as e:
                self.log(f"Ошибка GitHub: {e}")
                self.set_status("Ошибка проверки GitHub")
                self.root.after(0, lambda err=e: messagebox.showerror(
                    "Ошибка GitHub", f"Не удалось проверить обновления:\n{err}"
                ))

        threading.Thread(target=worker, daemon=True).start()

    def download_and_replace(self, asset_url: str):
        if not getattr(sys, "frozen", False):
            messagebox.showinfo(
                "Режим Python",
                "Автозамена работает у собранного teacher_admin.exe."
            )
            return

        self.set_status("Скачивание новой версии teacher_admin.exe...")
        self.log("GitHub: скачивание обновления...")

        def worker():
            try:
                cur_exe = os.path.abspath(sys.executable)
                new_exe = os.path.join(self.app_dir, "teacher_admin_new.exe")
                req = urllib.request.Request(asset_url, headers={"User-Agent": "LANMasterUpdater"})
                with urllib.request.urlopen(req, timeout=30) as r, open(new_exe, "wb") as out:
                    out.write(r.read())

                bat = os.path.join(tempfile.gettempdir(), "update_teacher.bat")
                with open(bat, "w", encoding="utf-8") as f:
                    f.write(
                        f'@echo off\n'
                        f'timeout /t 2 /nobreak >nul\n'
                        f'move /Y "{new_exe}" "{cur_exe}"\n'
                        f'start "" "{cur_exe}"\n'
                        f'del "%~f0"\n'
                    )
                subprocess.Popen(["cmd", "/c", bat], creationflags=0x08000000)
                self.root.after(0, self.on_close)
            except Exception as e:
                self.log(f"Ошибка скачивания: {e}")
                self.root.after(0, lambda err=e: messagebox.showerror("Ошибка", f"Не удалось обновить:\n{err}"))

        threading.Thread(target=worker, daemon=True).start()

    def open_firewall_ports(self):
        if sys.platform != "win32":
            return
        bat_path = os.path.join(tempfile.gettempdir(), "lan_fw_teacher.bat")
        log_path = os.path.join(tempfile.gettempdir(), "lan_fw_teacher.log")
        exe_path = os.path.abspath(sys.executable)
        try:
            with open(bat_path, "w", encoding="utf-8") as f:
                f.write(
                    f'@echo off\nchcp 65001 >nul\n(\n'
                    f'  netsh advfirewall firewall delete rule name="LANTeacher_Rev"\n'
                    f'  netsh advfirewall firewall delete rule name="LANTeacher_App"\n'
                    f'  netsh advfirewall firewall add rule name="LANTeacher_Rev" dir=in action=allow protocol=TCP localport={TEACHER_REV_PORT} profile=any\n'
                    f'  netsh advfirewall firewall add rule name="LANTeacher_App" dir=in action=allow program="{exe_path}" profile=any\n'
                    f'  netsh advfirewall firewall add rule name="LANTeacher_App_Out" dir=out action=allow program="{exe_path}" profile=any\n'
                    f') > "{log_path}" 2>&1\n'
                )
            ret = ctypes.windll.shell32.ShellExecuteW(None, "runas", bat_path, None, None, 0)
            if ret > 32:
                self.log("Настраиваю Брандмауэр на ПК учителя...")
                self.root.after(2000, lambda: self.read_fw_log(log_path))
        except Exception as e:
            self.log(f"Ошибка Брандмауэра: {e}")

    def read_fw_log(self, log_path: str):
        if os.path.exists(log_path):
            try:
                with open(log_path, "r", encoding="utf-8", errors="ignore") as f:
                    lines = [line.strip() for line in f if line.strip()]
                self.log("Брандмауэр учителя: " + (" | ".join(lines[-3:]) if lines else "выполнено"))
            except Exception:
                pass

    def reverse_tcp_server(self):
        srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        try:
            srv.bind(("0.0.0.0", TEACHER_REV_PORT))
            srv.listen(20)
            self.log(f"Сервер обратного приёма готов (TCP:{TEACHER_REV_PORT}).")
        except Exception as e:
            self.log(f"Ошибка запуска TCP:{TEACHER_REV_PORT}: {e}")
            return

        while True:
            try:
                client, addr = srv.accept()
                ip = addr[0]
                self.log(f"Входящее обратное TCP от студента {ip}:{addr[1]}!")
                self.root.after(0, lambda c=client, i=ip: self.on_reverse_student_connected(c, i))
            except Exception:
                pass

    def on_reverse_student_connected(self, client_sock: socket.socket, ip: str):
        if ip not in self.pcs:
            pc = RemotePC(ip, "PC", logger=self.log)
            self.pcs[ip] = pc
            self.rebuild_pc_list()
            self.rebuild_grid()
            self.save_computers()
        else:
            pc = self.pcs[ip]
        pc.attach_socket(
            client_sock,
            "Обратное TCP",
            on_status_change=lambda: self.root.after(0, self.update_card_statuses)
        )

    def ask_text_dialog(self, title: str, prompt: str, initial: str = ""):
        result = {"val": None}
        win = ctk.CTkToplevel(self.root)
        win.title(title)
        win.geometry("450x175")
        win.resizable(False, False)
        win.transient(self.root)
        win.grab_set()

        ctk.CTkLabel(win, text=prompt, font=ctk.CTkFont(size=13), wraplength=410).pack(
            anchor="w", padx=20, pady=(16, 8)
        )
        entry = ctk.CTkEntry(win, width=410, height=34)
        entry.pack(padx=20, pady=4)
        if initial:
            entry.insert(0, initial)
        entry.focus_set()

        def submit(event=None):
            result["val"] = entry.get()
            win.destroy()

        entry.bind("<Return>", submit)
        win.bind("<Escape>", lambda e: win.destroy())

        btn_row = ctk.CTkFrame(win, fg_color="transparent")
        btn_row.pack(fill=tk.X, padx=20, pady=14)
        ctk.CTkButton(btn_row, text="ОК", width=100, command=submit).pack(side=tk.RIGHT, padx=(8, 0))
        ctk.CTkButton(btn_row, text="Отмена", width=90, fg_color="#475569", command=win.destroy).pack(side=tk.RIGHT)

        self.root.wait_window(win)
        return result["val"]

    def build_ui(self):
        self.toolbar = ctk.CTkFrame(self.root, corner_radius=0)
        self.toolbar.pack(side=tk.TOP, fill=tk.X)

        row1 = ctk.CTkFrame(self.toolbar, fg_color="transparent")
        row1.pack(fill=tk.X, padx=8, pady=(8, 3))

        row2 = ctk.CTkFrame(self.toolbar, fg_color="transparent")
        row2.pack(fill=tk.X, padx=8, pady=(3, 8))

        self.left_toggle_btn = ctk.CTkButton(
            row1, text="◀ Окна", width=85, height=34,
            font=ctk.CTkFont(size=12, weight="bold"),
            fg_color="#334155", command=self.toggle_left_panel
        )
        self.left_toggle_btn.pack(side=tk.LEFT, padx=(4, 6))

        top_buttons = [
            ("🔍 Найти ПК", self.scan_lan, "#2563eb", 125),
            ("➕ По IP", self.add_manual_ip, None, 100),
            ("☑️ Все / Снять", self.toggle_select_all, None, 125),
            ("📺 Демо экрана", self.toggle_demo, "#7c3aed", 135),
            ("🛡️ Брандмауэр", self.open_firewall_ports, "#0284c7", 125),
            ("🔄 Обновление", self.check_github_update, "#059669", 125),
            ("🛠️ Лог", self.toggle_log_panel, "#0f766e", 80),
        ]
        for text, cmd, color, w in top_buttons:
            btn = ctk.CTkButton(
                row1, text=text, command=cmd, width=w, height=34,
                font=ctk.CTkFont(size=12, weight="bold"),
                fg_color=color if color else ("#475569", "#334155")
            )
            btn.pack(side=tk.LEFT, padx=3)
            if "Демо" in text:
                self.demo_btn = btn

        self.theme_btn = ctk.CTkButton(
            row1, text="🌙/☀️", width=55, height=34,
            command=self.toggle_theme, fg_color=("gray70", "#1e293b")
        )
        self.theme_btn.pack(side=tk.RIGHT, padx=4)

        bottom_buttons = [
            ("🔒 Заблокировать", lambda: self.mass_lock(True), "#dc2626", 135),
            ("🔓 Разблокировать", lambda: self.mass_lock(False), "#16a34a", 145),
            ("📢 Общее сообщение", self.broadcast_message, "#2563eb", 165),
            ("📁 Отправить файл", self.mass_file, None, 145),
            ("🌐 Сайт / Программа", self.mass_run_or_url, None, 155),
            ("📸 Скриншот", self.mass_screenshot, None, 120),
            ("⚡ Питание", self.mass_power_menu, "#b45309", 115),
        ]
        for text, cmd, color, w in bottom_buttons:
            ctk.CTkButton(
                row2, text=text, command=cmd, width=w, height=34,
                font=ctk.CTkFont(size=12, weight="bold"),
                fg_color=color if color else ("#475569", "#334155")
            ).pack(side=tk.LEFT, padx=4)

        self.status_bar = ctk.CTkFrame(self.root, height=28, corner_radius=0)
        self.status_bar.pack(side=tk.BOTTOM, fill=tk.X)
        my_ips = ", ".join(get_local_ips()) or "не определён"
        self.status_text = ctk.CTkLabel(
            self.status_bar,
            text=f"Ваши IP: {my_ips} | ПКМ по окну — индивидуальное меню",
            font=ctk.CTkFont(size=12)
        )
        self.status_text.pack(side=tk.LEFT, padx=12, pady=2)

        self.log_container = ctk.CTkFrame(self.root, height=145)
        self.log_container.pack_propagate(False)

        log_hdr = ctk.CTkFrame(self.log_container, fg_color="transparent", height=28)
        log_hdr.pack(fill=tk.X, padx=8, pady=(4, 2))
        ctk.CTkLabel(
            log_hdr, text="🛠️ Проверочный лог (Диагностика сети и команд)",
            font=ctk.CTkFont(size=12, weight="bold")
        ).pack(side=tk.LEFT)
        ctk.CTkButton(log_hdr, text="Очистить", width=80, height=24, fg_color="#475569", command=self.clear_log).pack(side=tk.RIGHT, padx=4)
        ctk.CTkButton(log_hdr, text="📋 Копировать лог", width=130, height=24, command=self.copy_log).pack(side=tk.RIGHT, padx=4)

        log_wrap = tk.Frame(self.log_container, bg="#020617")
        log_wrap.pack(fill=tk.BOTH, expand=True, padx=8, pady=(0, 6))
        sb = tk.Scrollbar(log_wrap)
        sb.pack(side=tk.RIGHT, fill=tk.Y)
        self.log_box = tk.Text(
            log_wrap, bg="#020617", fg="#e2e8f0", font=("Consolas", 9),
            relief=tk.FLAT, yscrollcommand=sb.set, state=tk.DISABLED
        )
        self.log_box.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        sb.config(command=self.log_box.yview)

        self.workspace = ctk.CTkFrame(self.root, fg_color="transparent")
        self.workspace.pack(fill=tk.BOTH, expand=True, padx=10, pady=6)

        self.left_panel = ctk.CTkFrame(self.workspace, width=240, corner_radius=10)
        self.left_panel.pack(side=tk.LEFT, fill=tk.Y, padx=(0, 8))
        self.left_panel.pack_propagate(False)

        lp_hdr = ctk.CTkFrame(self.left_panel, fg_color="transparent")
        lp_hdr.pack(fill=tk.X, padx=10, pady=(10, 4))
        ctk.CTkLabel(
            lp_hdr, text="🖥️ Окна ПК", font=ctk.CTkFont(size=13, weight="bold")
        ).pack(side=tk.LEFT)
        ctk.CTkButton(
            lp_hdr, text="◀", width=28, height=24, fg_color="#334155",
            command=self.toggle_left_panel
        ).pack(side=tk.RIGHT)

        lp_btns = ctk.CTkFrame(self.left_panel, fg_color="transparent")
        lp_btns.pack(fill=tk.X, padx=10, pady=(0, 6))
        ctk.CTkButton(
            lp_btns, text="Показать все", height=24, width=98, fg_color="#334155",
            font=ctk.CTkFont(size=11), command=lambda: self.set_all_visible(True)
        ).pack(side=tk.LEFT, padx=(0, 4))
        ctk.CTkButton(
            lp_btns, text="Скрыть все", height=24, width=98, fg_color="#334155",
            font=ctk.CTkFont(size=11), command=lambda: self.set_all_visible(False)
        ).pack(side=tk.RIGHT)

        self.pc_list_scroll = ctk.CTkScrollableFrame(self.left_panel, fg_color="transparent")
        self.pc_list_scroll.pack(fill=tk.BOTH, expand=True, padx=6, pady=(0, 8))

        self.main_container = ctk.CTkFrame(self.workspace, fg_color="transparent")
        self.main_container.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)

        self.grid_scroll = ctk.CTkScrollableFrame(self.main_container)
        self.grid_scroll.pack(fill=tk.BOTH, expand=True)

        self.full_frame = ctk.CTkFrame(self.main_container, fg_color="transparent")

        full_bar = ctk.CTkFrame(self.full_frame, height=46)
        full_bar.pack(fill=tk.X, pady=(0, 6))

        ctk.CTkButton(
            full_bar, text="⬅ Назад к сетке", command=self.close_fullscreen,
            width=140, fg_color="#475569"
        ).pack(side=tk.LEFT, padx=6, pady=6)

        self.full_title = ctk.CTkLabel(full_bar, text="", font=ctk.CTkFont(size=14, weight="bold"))
        self.full_title.pack(side=tk.LEFT, padx=12)

        self.control_switch = ctk.CTkSwitch(full_bar, text="Управление мышью и клавиатурой")
        self.control_switch.select()
        self.control_switch.pack(side=tk.LEFT, padx=15)

        ctk.CTkButton(
            full_bar, text="⌨️ Ввести текст", width=130,
            command=self.full_paste_text
        ).pack(side=tk.RIGHT, padx=6)

        ctk.CTkButton(
            full_bar, text="📸 Скрин", width=95,
            command=lambda: self.save_pc_screenshot(self.full_pc) if self.full_pc else None
        ).pack(side=tk.RIGHT, padx=4)

        self.full_canvas = tk.Canvas(self.full_frame, bg="#0b0f19", highlightthickness=0)
        self.full_canvas.pack(fill=tk.BOTH, expand=True)

        self.full_canvas.bind("<Motion>", self.on_canvas_move)
        self.full_canvas.bind("<Button-1>", lambda e: self.on_canvas_click(e, "left", 1))
        self.full_canvas.bind("<Double-Button-1>", lambda e: self.on_canvas_click(e, "left", 2))
        self.full_canvas.bind("<Button-3>", lambda e: self.on_canvas_click(e, "right", 1))
        self.full_canvas.bind("<MouseWheel>", self.on_canvas_scroll)
        self.full_canvas.bind("<Key>", self.on_canvas_key)

    def set_status(self, msg: str):
        self.root.after(0, lambda: self.status_text.configure(text=msg))

    def toggle_theme(self):
        cur = ctk.get_appearance_mode()
        ctk.set_appearance_mode("Light" if cur == "Dark" else "Dark")

    # ---------- Контекстное меню каждого ПК (ПКМ и кнопка «⋮ Меню») ----------
    def show_pc_context_menu(self, pc: RemotePC, x_root: int, y_root: int):
        menu = tk.Menu(
            self.root, tearoff=0,
            bg="#1e293b", fg="#f8fafc",
            activebackground="#2563eb", activeforeground="white",
            font=("Segoe UI", 10), bd=0
        )
        menu.add_command(
            label=f"💬 Личное сообщение ({pc.name})",
            command=lambda: self.send_individual_message(pc)
        )
        menu.add_separator()
        menu.add_command(label="🖥️ Управлять экраном", command=lambda: self.open_fullscreen(pc))
        lock_lbl = "🔓 Разблокировать экран" if pc.locked else "🔒 Заблокировать экран"
        menu.add_command(label=lock_lbl, command=lambda: self.toggle_single_lock(pc))
        menu.add_command(label="📁 Отправить файл", command=lambda: self.mass_file([pc]))
        menu.add_command(label="🌐 Открыть сайт / программу", command=lambda: self.mass_run_or_url([pc]))
        menu.add_command(label="📸 Сделать скриншот", command=lambda: self.mass_screenshot([pc]))
        menu.add_separator()
        menu.add_command(
            label="🔌 Переподключить / Тест",
            command=lambda: pc.connect(on_status_change=lambda: self.root.after(0, self.update_card_statuses), verbose=True)
        )
        menu.add_command(label="⚡ Питание (Перезагр. / Выкл.)", command=lambda: self.mass_power_menu([pc]))
        menu.add_separator()
        menu.add_command(label="🗑️ Удалить из списка", command=lambda: self.remove_pc(pc.ip))

        try:
            menu.tk_popup(x_root, y_root)
        finally:
            menu.grab_release()

    def send_individual_message(self, pc: RemotePC):
        if not pc.connected:
            messagebox.showinfo("Офлайн", f"ПК {pc.name} ({pc.ip}) сейчас не в сети.")
            return
        txt = self.ask_text_dialog(
            f"Личное сообщение -> {pc.name}",
            f"Сообщение только для {pc.name} ({pc.ip}):"
        )
        if txt:
            pc.send_cmd({"cmd": "msg", "title": "📩 Личное сообщение от администратора", "text": txt})
            self.log(f"Личное сообщение -> {pc.name} ({pc.ip})")

    def broadcast_message(self):
        online_pcs = [pc for pc in self.pcs.values() if pc.connected]
        if not online_pcs:
            messagebox.showwarning("Нет ПК онлайн", "Ни один компьютер сейчас не подключён.")
            return
        txt = self.ask_text_dialog(
            "Общее сообщение всем",
            f"Сообщение увидят все компьютеры в сети ({len(online_pcs)} шт.):"
        )
        if txt:
            for pc in online_pcs:
                pc.send_cmd({"cmd": "msg", "title": "📢 Общее сообщение администратора", "text": txt})
            self.log(f"Общее сообщение отправлено на {len(online_pcs)} ПК.")

    # ---------- Список ПК и видимость окон ----------
    def set_all_visible(self, state: bool):
        for pc in self.pcs.values():
            pc.visible_var.set(state)
        self.rebuild_grid()

    def rebuild_pc_list(self):
        for w in self.pc_list_scroll.winfo_children():
            w.destroy()

        for pc in self.pcs.values():
            row = ctk.CTkFrame(self.pc_list_scroll, corner_radius=8)
            row.pack(fill=tk.X, pady=3)

            cb = ctk.CTkCheckBox(
                row, text=f"{pc.name}", variable=pc.visible_var,
                command=self.rebuild_grid, font=ctk.CTkFont(size=12, weight="bold")
            )
            cb.pack(side=tk.LEFT, padx=8, pady=6)

            pc.side_status_lbl = ctk.CTkLabel(row, text="⚪", font=ctk.CTkFont(size=11))
            pc.side_status_lbl.pack(side=tk.RIGHT, padx=8)

            ip_lbl = ctk.CTkLabel(row, text=pc.ip, text_color="#94a3b8", font=ctk.CTkFont(size=10))
            ip_lbl.pack(side=tk.RIGHT, padx=2)

            for w in (row, ip_lbl, pc.side_status_lbl):
                w.bind("<Button-3>", lambda e, target=pc: self.show_pc_context_menu(target, e.x_root, e.y_root))
            try:
                cb._text_label.bind("<Button-3>", lambda e, target=pc: self.show_pc_context_menu(target, e.x_root, e.y_root))
            except Exception:
                pass

    def load_computers(self):
        if os.path.exists(self.config_path):
            try:
                with open(self.config_path, "r", encoding="utf-8") as f:
                    items = json.load(f)
                for item in items:
                    self.add_or_update_pc(item["ip"], item.get("name", "PC"), item.get("bind_ip"), save=False)
            except Exception:
                pass

    def save_computers(self):
        data = [{"ip": pc.ip, "name": pc.name, "bind_ip": pc.bind_ip} for pc in self.pcs.values()]
        try:
            with open(self.config_path, "w", encoding="utf-8") as f:
                json.dump(data, f, ensure_ascii=False, indent=2)
        except Exception:
            pass

    def add_or_update_pc(self, ip: str, name: str = "PC", bind_ip: str | None = None, save: bool = True):
        if ip not in self.pcs:
            pc = RemotePC(ip, name, logger=self.log)
            pc.bind_ip = bind_ip
            self.pcs[ip] = pc
            self.rebuild_pc_list()
            self.rebuild_grid()
            pc.connect(on_status_change=lambda: self.root.after(0, self.update_card_statuses), verbose=True)
        else:
            if name and name != "PC":
                self.pcs[ip].name = name
                self.rebuild_pc_list()
            if bind_ip:
                self.pcs[ip].bind_ip = bind_ip
            if not self.pcs[ip].connected:
                self.pcs[ip].connect(on_status_change=lambda: self.root.after(0, self.update_card_statuses), verbose=True)
        if save:
            self.save_computers()

    def remove_pc(self, ip: str):
        pc = self.pcs.pop(ip, None)
        if pc:
            pc.disconnect()
            self.save_computers()
            self.rebuild_pc_list()
            self.rebuild_grid()
            self.log(f"Удалён ПК: {ip}")

    def rebuild_grid(self):
        for w in self.grid_scroll.winfo_children():
            w.destroy()

        for pc in self.pcs.values():
            pc.card_frame = None
            pc.status_lbl = None
            pc.preview_lbl = None

        visible_pcs = [pc for pc in self.pcs.values() if pc.visible_var.get()]
        if not visible_pcs:
            ctk.CTkLabel(
                self.grid_scroll,
                text="Нет видимых окон.\nПоставьте галочки в списке слева или нажмите «Показать все».",
                font=ctk.CTkFont(size=14), text_color="#94a3b8"
            ).pack(pady=60)
            self.update_card_statuses()
            return

        cols = min(self.grid_cols, max(1, len(visible_pcs)))
        for col in range(3):
            self.grid_scroll.grid_columnconfigure(col, weight=1 if col < cols else 0)

        preview_h = 340 if cols == 1 else (240 if cols == 2 else 185)

        for idx, pc in enumerate(visible_pcs):
            r, c = divmod(idx, cols)
            card = ctk.CTkFrame(self.grid_scroll, corner_radius=12, border_width=2, border_color="#334155")
            card.grid(row=r, column=c, padx=8, pady=8, sticky="nsew")
            pc.card_frame = card

            top = ctk.CTkFrame(card, fg_color="transparent")
            top.pack(fill=tk.X, padx=10, pady=(8, 4))

            ctk.CTkCheckBox(
                top, text=f"{pc.name} ({pc.ip})", variable=pc.selected_var,
                font=ctk.CTkFont(size=12, weight="bold")
            ).pack(side=tk.LEFT)

            pc.status_lbl = ctk.CTkLabel(top, text="⚪ ...", font=ctk.CTkFont(size=11))
            pc.status_lbl.pack(side=tk.RIGHT)

            preview_bg = tk.Frame(card, bg="#0f172a", width=330, height=preview_h)
            preview_bg.pack(padx=10, pady=4, fill=tk.BOTH, expand=True)
            preview_bg.pack_propagate(False)

            pc.preview_lbl = tk.Label(
                preview_bg, bg="#0f172a", fg="#64748b",
                text="Нет сигнала", font=("Segoe UI", 11), cursor="hand2"
            )
            pc.preview_lbl.pack(fill=tk.BOTH, expand=True)
            pc.preview_lbl.bind("<Double-Button-1>", lambda e, target=pc: self.open_fullscreen(target))
            pc.frame_dirty = True

            # ПКМ по карточке или экрану открывает меню с личным сообщением и функциями
            for w in (card, top, pc.status_lbl, pc.preview_lbl):
                w.bind("<Button-3>", lambda e, target=pc: self.show_pc_context_menu(target, e.x_root, e.y_root))

            bottom = ctk.CTkFrame(card, fg_color="transparent")
            bottom.pack(fill=tk.X, padx=10, pady=(4, 8))

            ctk.CTkButton(
                bottom, text="🖥️ Управлять", height=28, width=105,
                command=lambda target=pc: self.open_fullscreen(target)
            ).pack(side=tk.LEFT, padx=(0, 4))

            menu_btn = ctk.CTkButton(
                bottom, text="⋮ Меню", height=28, width=72, fg_color="#334155"
            )
            menu_btn.configure(
                command=lambda target=pc, b=menu_btn: self.show_pc_context_menu(
                    target, b.winfo_rootx(), b.winfo_rooty() + b.winfo_height()
                )
            )
            menu_btn.pack(side=tk.LEFT, padx=2)

            ctk.CTkButton(
                bottom, text="🔒", height=28, width=34, fg_color="#dc2626",
                command=lambda target=pc: self.toggle_single_lock(target)
            ).pack(side=tk.LEFT, padx=2)

            ctk.CTkButton(
                bottom, text="💬", height=28, width=34, fg_color="#2563eb",
                command=lambda target=pc: self.send_individual_message(target)
            ).pack(side=tk.LEFT, padx=2)

            ctk.CTkButton(
                bottom, text="🗑️", height=28, width=34, fg_color="#334155",
                command=lambda ip_addr=pc.ip: self.remove_pc(ip_addr)
            ).pack(side=tk.RIGHT)

        self.update_card_statuses()

    def update_card_statuses(self):
        online = 0
        for pc in self.pcs.values():
            if pc.connected:
                online += 1
                dot = "🔒" if pc.locked else ("📺" if pc.demo else "🟢")
                if pc.side_status_lbl:
                    pc.side_status_lbl.configure(text=dot)
                if pc.status_lbl:
                    if pc.locked:
                        pc.status_lbl.configure(text="🔒 Блок", text_color="#ef4444")
                    elif pc.demo:
                        pc.status_lbl.configure(text="📺 Демо", text_color="#a855f7")
                    else:
                        pc.status_lbl.configure(text="🟢 Онлайн", text_color="#22c55e")
            else:
                if pc.side_status_lbl:
                    pc.side_status_lbl.configure(text="⚪")
                if pc.status_lbl:
                    pc.status_lbl.configure(text="⚪ Офлайн", text_color="#94a3b8")
                if pc.preview_lbl:
                    pc.preview_lbl.configure(image="", text="Офлайн")
        self.set_status(f"Компьютеров: {len(self.pcs)} | Онлайн: {online} | ПКМ по экрану — индивидуальное меню")

    def auto_reconnect_loop(self):
        for pc in list(self.pcs.values()):
            if not pc.connected and not pc.connecting:
                pc.connect(on_status_change=lambda: self.root.after(0, self.update_card_statuses), verbose=False)
        self.root.after(5000, self.auto_reconnect_loop)

    def refresh_thumbnails(self):
        if self.full_pc is None:
            for pc in list(self.pcs.values()):
                if (
                    pc.visible_var.get()
                    and pc.connected
                    and pc.frame_dirty
                    and pc.latest_frame
                    and pc.preview_lbl
                ):
                    pc.frame_dirty = False
                    try:
                        img = Image.open(BytesIO(pc.latest_frame))
                        pw = max(160, pc.preview_lbl.winfo_width())
                        ph = max(90, pc.preview_lbl.winfo_height())
                        scale = min(pw / img.width, ph / img.height)
                        nw, nh = max(1, int(img.width * scale)), max(1, int(img.height * scale))
                        img = img.resize((nw, nh), RESAMPLE_FILTER)
                        pc.thumb_photo = ImageTk.PhotoImage(img)
                        pc.preview_lbl.configure(image=pc.thumb_photo, text="")
                    except Exception:
                        pass
        self.root.after(45, self.refresh_thumbnails)

    def scan_lan(self):
        self.set_status("Сканирование всех сетевых подключений (LAN / Wi-Fi)...")
        self.log("--- Старт поиска ПК (UDP Broadcast) ---")

        def worker():
            sockets = []
            local_ips = get_local_ips()

            for lip in local_ips:
                try:
                    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
                    s.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
                    s.bind((lip, 0))
                    s.settimeout(0.35)
                    parts = lip.split(".")
                    bcast = f"{parts[0]}.{parts[1]}.{parts[2]}.255"
                    sockets.append((s, lip, ["255.255.255.255", bcast]))
                except Exception:
                    pass

            if not sockets:
                s0 = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
                s0.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
                s0.settimeout(0.35)
                sockets.append((s0, None, ["255.255.255.255"]))

            for s, lip, targets in sockets:
                for t in targets:
                    try:
                        s.sendto(b"LANSCHOOL_DISCOVER", (t, UDP_PORT))
                    except Exception:
                        pass

            found_ips = set()
            end_time = time.time() + 1.6
            while time.time() < end_time:
                for s, lip, _ in sockets:
                    try:
                        data, addr = s.recvfrom(1024)
                        info = json.loads(data.decode("utf-8"))
                        ip = addr[0]
                        name = info.get("name", "PC")
                        if ip not in found_ips:
                            found_ips.add(ip)
                            self.log(f"UDP ОТВЕТ от {name} ({ip}) через {lip}")
                            self.root.after(0, lambda i=ip, n=name, b=lip: self.add_or_update_pc(i, n, b))
                    except socket.timeout:
                        pass
                    except Exception:
                        pass

            for s, _, _ in sockets:
                try:
                    s.close()
                except Exception:
                    pass

            if found_ips:
                self.set_status(f"Найдено ПК: {len(found_ips)}")
            else:
                self.log("UDP: ни один student_agent не откликнулся.")
                self.set_status("Никто не откликнулся.")

        threading.Thread(target=worker, daemon=True).start()

    def add_manual_ip(self):
        ip = self.ask_text_dialog("Добавить ПК", "Введите IP-адрес компьютера:", "192.168.10.2")
        if ip and ip.strip():
            self.add_or_update_pc(ip.strip(), "PC")

    def toggle_select_all(self):
        vals = [pc.selected_var.get() for pc in self.pcs.values()]
        target = not all(vals) if vals else True
        for pc in self.pcs.values():
            pc.selected_var.set(target)

    def get_target_pcs(self, explicit_targets=None) -> list[RemotePC]:
        if explicit_targets is not None:
            online = [pc for pc in explicit_targets if pc.connected]
            if not online:
                messagebox.showinfo("Офлайн", "Этот компьютер сейчас не в сети.")
            return online
        selected = [pc for pc in self.pcs.values() if pc.selected_var.get() and pc.connected]
        if not selected:
            messagebox.showwarning("Внимание", "Нет выбранных компьютеров в сети (онлайн).")
        return selected

    def toggle_single_lock(self, pc: RemotePC):
        if not pc.connected:
            messagebox.showinfo("Офлайн", "Этот ПК сейчас не в сети.")
            return
        pc.locked = not pc.locked
        pc.send_cmd({"cmd": "lock" if pc.locked else "unlock"})
        self.update_card_statuses()

    def mass_lock(self, lock: bool):
        for pc in self.get_target_pcs():
            pc.locked = lock
            pc.send_cmd({"cmd": "lock" if lock else "unlock"})
        self.update_card_statuses()

    def mass_run_or_url(self, explicit_targets=None):
        targets = self.get_target_pcs(explicit_targets)
        if not targets:
            return
        val = self.ask_text_dialog(
            "Открыть сайт / Запустить программу",
            "Введите ссылку (https://...) ИЛИ программу (например, notepad.exe):",
            "https://google.com"
        )
        if val:
            val = val.strip()
            cmd = {"cmd": "url", "url": val} if val.startswith(("http://", "https://")) else {"cmd": "run", "target": val}
            for pc in targets:
                pc.send_cmd(cmd)

    def mass_file(self, explicit_targets=None):
        targets = self.get_target_pcs(explicit_targets)
        if not targets:
            return
        filepath = filedialog.askopenfilename(title="Выберите файл для отправки")
        if not filepath:
            return
        open_after = messagebox.askyesno("Передача файла", "Открыть файл автоматически на удалённых ПК после получения?")
        try:
            with open(filepath, "rb") as f:
                raw_bytes = f.read()
            meta = json.dumps({"name": os.path.basename(filepath), "open": open_after}).encode("utf-8")
            packet = struct.pack(">I", len(meta)) + meta + raw_bytes

            def worker():
                ok = 0
                for pc in targets:
                    if pc.send_raw(b"T", packet):
                        ok += 1
                self.log(f"Файл «{os.path.basename(filepath)}» отправлен на {ok} ПК.")

            threading.Thread(target=worker, daemon=True).start()
        except Exception as e:
            messagebox.showerror("Ошибка", f"Не удалось прочитать файл:\n{e}")

    def save_pc_screenshot(self, pc: RemotePC):
        if not pc or not pc.latest_frame:
            return False
        os.makedirs(self.screenshots_dir, exist_ok=True)
        fname = f"{pc.name}_{pc.ip}_{time.strftime('%Y-%m-%d_%H-%M-%S')}.jpg"
        path = os.path.join(self.screenshots_dir, fname)
        with open(path, "wb") as f:
            f.write(pc.latest_frame)
        self.log(f"Сохранён скриншот: {fname}")
        return True

    def mass_screenshot(self, explicit_targets=None):
        targets = self.get_target_pcs(explicit_targets)
        if not targets:
            return
        cnt = sum(1 for pc in targets if self.save_pc_screenshot(pc))
        if cnt > 0:
            if messagebox.askyesno("Скриншоты сохранены", f"Сохранено снимков: {cnt}.\nОткрыть папку Screenshots?"):
                if sys.platform == "win32":
                    os.startfile(self.screenshots_dir)

    def mass_power_menu(self, explicit_targets=None):
        targets = self.get_target_pcs(explicit_targets)
        if not targets:
            return

        win = ctk.CTkToplevel(self.root)
        win.title("Управление питанием")
        win.geometry("320x230")
        win.transient(self.root)
        win.grab_set()

        ctk.CTkLabel(win, text=f"Выбрано ПК: {len(targets)}", font=ctk.CTkFont(size=14, weight="bold")).pack(pady=12)

        def do_power(mode, label):
            if messagebox.askyesno("Подтверждение", f"Точно выполнить «{label}» на {len(targets)} ПК?", parent=win):
                for pc in targets:
                    pc.send_cmd({"cmd": "power", "mode": mode})
                win.destroy()

        ctk.CTkButton(win, text="🔄 Перезагрузить", fg_color="#d97706", command=lambda: do_power("reboot", "Перезагрузка")).pack(fill=tk.X, padx=30, pady=6)
        ctk.CTkButton(win, text="⏻ Выключить ПК", fg_color="#dc2626", command=lambda: do_power("shutdown", "Выключение")).pack(fill=tk.X, padx=30, pady=6)
        ctk.CTkButton(win, text="🚪 Выйти из системы", fg_color="#475569", command=lambda: do_power("logoff", "Выход из системы")).pack(fill=tk.X, padx=30, pady=6)

    def toggle_demo(self):
        if self.demo_running:
            self.stop_demo()
        else:
            self.start_demo()

    def start_demo(self):
        targets = self.get_target_pcs()
        if not targets:
            return
        self.demo_running = True
        self.demo_stop_event.clear()
        self.demo_btn.configure(text="⏹ Стоп демо", fg_color="#ef4444")

        for pc in targets:
            pc.demo = True
            pc.send_cmd({"cmd": "demo_start"})
        self.update_card_statuses()

        def broadcast_loop():
            with mss.mss() as sct:
                monitor = sct.monitors[1] if len(sct.monitors) > 1 else sct.monitors[0]
                while not self.demo_stop_event.is_set():
                    try:
                        t0 = time.perf_counter()
                        raw = sct.grab(monitor)
                        img = Image.frombytes("RGB", raw.size, raw.bgra, "raw", "BGRX")
                        if img.width > 1280:
                            ratio = 1280 / img.width
                            img = img.resize((1280, int(img.height * ratio)), RESAMPLE_FILTER)
                        buf = BytesIO()
                        img.save(buf, format="JPEG", quality=58)
                        data = buf.getvalue()
                        for pc in targets:
                            if pc.connected and pc.demo:
                                pc.send_raw(b"D", data)
                        sleep_t = 0.045 - (time.perf_counter() - t0)
                        if sleep_t > 0.002:
                            time.sleep(sleep_t)
                    except Exception:
                        break

        threading.Thread(target=broadcast_loop, daemon=True).start()

    def stop_demo(self):
        self.demo_running = False
        self.demo_stop_event.set()
        self.demo_btn.configure(text="📺 Демо экрана", fg_color="#7c3aed")
        for pc in self.pcs.values():
            if pc.demo:
                pc.demo = False
                pc.send_cmd({"cmd": "demo_stop"})
        self.update_card_statuses()

    def open_fullscreen(self, pc: RemotePC):
        if not pc.connected:
            messagebox.showinfo("Офлайн", f"Компьютер {pc.ip} сейчас не в сети.")
            return
        self.full_pc = pc
        pc.frame_dirty = True
        pc.send_cmd({"cmd": "quality", "high": True})
        self.full_title.configure(text=f"Управление: {pc.name} ({pc.ip})")
        self.grid_scroll.pack_forget()
        self.full_frame.pack(fill=tk.BOTH, expand=True)
        self.full_canvas.focus_set()

    def close_fullscreen(self):
        if self.full_pc:
            self.full_pc.send_cmd({"cmd": "quality", "high": False})
            self.full_pc = None
        self.full_frame.pack_forget()
        self.grid_scroll.pack(fill=tk.BOTH, expand=True)

    def refresh_fullscreen(self):
        if self.full_pc is not None:
            if not self.full_pc.connected:
                self.close_fullscreen()
            elif self.full_pc.frame_dirty and self.full_pc.latest_frame:
                self.full_pc.frame_dirty = False
                cw = self.full_canvas.winfo_width()
                ch = self.full_canvas.winfo_height()
                if cw > 20 and ch > 20:
                    try:
                        img = Image.open(BytesIO(self.full_pc.latest_frame))
                        scale = min(cw / img.width, ch / img.height)
                        nw, nh = max(1, int(img.width * scale)), max(1, int(img.height * scale))
                        img = img.resize((nw, nh), RESAMPLE_FILTER)
                        self.full_photo = ImageTk.PhotoImage(img)
                        x0 = (cw - nw) // 2
                        y0 = (ch - nh) // 2
                        self.img_box = (x0, y0, nw, nh)
                        self.full_canvas.delete("all")
                        self.full_canvas.create_image(x0, y0, anchor=tk.NW, image=self.full_photo)
                    except Exception:
                        pass
        self.root.after(16, self.refresh_fullscreen)

    def map_coords(self, event):
        x0, y0, nw, nh = self.img_box
        if x0 <= event.x <= x0 + nw and y0 <= event.y <= y0 + nh:
            return (event.x - x0) / nw, (event.y - y0) / nh
        return None

    def on_canvas_move(self, event):
        if not self.full_pc or not self.control_switch.get():
            return
        now = time.time()
        if now - self.last_move_time < 0.025:
            return
        coords = self.map_coords(event)
        if coords:
            self.last_move_time = now
            self.full_pc.send_cmd({"cmd": "move", "x": coords[0], "y": coords[1]})

    def on_canvas_click(self, event, btn: str, clicks: int):
        self.full_canvas.focus_set()
        if not self.full_pc or not self.control_switch.get():
            return
        coords = self.map_coords(event)
        if coords:
            self.full_pc.send_cmd({"cmd": "click", "x": coords[0], "y": coords[1], "btn": btn, "clicks": clicks})

    def on_canvas_scroll(self, event):
        if not self.full_pc or not self.control_switch.get():
            return
        self.full_pc.send_cmd({"cmd": "scroll", "delta": int(event.delta)})

    def on_canvas_key(self, event):
        if not self.full_pc or not self.control_switch.get():
            return
        self.full_pc.send_cmd({"cmd": "key", "keysym": event.keysym, "char": event.char})

    def full_paste_text(self):
        if not self.full_pc:
            return
        txt = self.ask_text_dialog("Вставка текста", "Введите любой текст (русский или английский):")
        if txt:
            self.full_pc.send_cmd({"cmd": "paste_text", "text": txt})

    def on_close(self):
        self.stop_demo()
        for pc in self.pcs.values():
            pc.disconnect()
        self.root.destroy()


if __name__ == "__main__":
    app = VeyonCloneApp()
    app.root.mainloop()