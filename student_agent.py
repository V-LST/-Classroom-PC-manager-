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
import webbrowser
import urllib.request
from io import BytesIO
import tkinter as tk
from tkinter import messagebox, simpledialog

import mss
import pystray
from PIL import Image, ImageTk, ImageDraw

try:
    import winreg
except ImportError:
    winreg = None

try:
    import pyautogui
    pyautogui.FAILSAFE = False
except ImportError:
    pyautogui = None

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
AUTOSTART_NAME = "LANStudentAgent"


def get_app_dir():
    if getattr(sys, "frozen", False):
        return os.path.dirname(sys.executable)
    return os.path.dirname(os.path.abspath(__file__))


def get_autostart_cmd():
    if getattr(sys, "frozen", False):
        return f'"{os.path.abspath(sys.executable)}" --tray'
    return f'"{sys.executable}" "{os.path.abspath(__file__)}" --tray'


def is_autostart_enabled():
    if not winreg or sys.platform != "win32":
        return False
    try:
        key = winreg.OpenKey(
            winreg.HKEY_CURRENT_USER,
            r"Software\Microsoft\Windows\CurrentVersion\Run",
            0,
            winreg.KEY_READ
        )
        winreg.QueryValueEx(key, AUTOSTART_NAME)
        winreg.CloseKey(key)
        return True
    except Exception:
        return False


def set_autostart(enable: bool):
    if not winreg or sys.platform != "win32":
        return False
    try:
        key = winreg.OpenKey(
            winreg.HKEY_CURRENT_USER,
            r"Software\Microsoft\Windows\CurrentVersion\Run",
            0,
            winreg.KEY_SET_VALUE
        )
        if enable:
            winreg.SetValueEx(key, AUTOSTART_NAME, 0, winreg.REG_SZ, get_autostart_cmd())
        else:
            try:
                winreg.DeleteValue(key, AUTOSTART_NAME)
            except FileNotFoundError:
                pass
        winreg.CloseKey(key)
        return True
    except Exception:
        return False


def create_tray_icon_image(dot_color="#22c55e"):
    img = Image.new("RGBA", (64, 64), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((6, 8, 58, 46), radius=8, fill="#1d4ed8", outline="#93c5fd", width=3)
    d.rectangle((26, 46, 38, 54), fill="#93c5fd")
    d.rounded_rectangle((18, 53, 46, 58), radius=2, fill="#93c5fd")
    d.ellipse((40, 28, 60, 48), fill=dot_color, outline="#0f172a", width=3)
    return img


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
    if not ips:
        ips.append("127.0.0.1")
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


class StudentAgent:
    def __init__(self):
        self.ui_queue = queue.Queue()
        self.demo_queue = queue.Queue(maxsize=2)
        self.high_quality = False
        self.is_locked = False
        self.admin_connected = False
        self.reverse_trying = False
        self.current_stop = None
        self.running = True
        self.tray_notified = False
        self.tray_icon = None

        self.app_dir = get_app_dir()
        self.settings_path = os.path.join(self.app_dir, "student_settings.json")

        self.root = tk.Tk()
        self.root.title(f"LAN Student v{APP_VERSION} — Режим ученика")
        self.root.geometry("540x485")
        self.root.configure(bg="#0f172a")
        self.root.resizable(False, False)

        self.lock_win = None
        self.lock_time_lbl = None
        self.demo_win = None
        self.demo_lbl = None
        self.demo_photo = None

        self.init_autostart()
        self.autostart_var = tk.BooleanVar(value=is_autostart_enabled())

        self.ips = get_local_ips()
        self.build_ui()
        self.start_tray_icon()

        if "--tray" in sys.argv:
            self.root.withdraw()

        threading.Thread(target=self.udp_discovery_server, daemon=True).start()
        threading.Thread(target=self.tcp_server, daemon=True).start()

        self.log(f"Агент v{APP_VERSION} запущен. Имя ПК: {socket.gethostname()}")
        self.log(f"IP адреса этого ПК: {', '.join(self.ips)}")
        self.log(f"Автозапуск при старте ПК: {'ВКЛ' if self.autostart_var.get() else 'ВЫКЛ'}")

        self.root.after(40, self.process_queues)
        self.root.after(1000, self.update_lock_clock)
        self.root.protocol("WM_DELETE_WINDOW", self.hide_to_tray)
        self.root.mainloop()

    def load_settings(self):
        if os.path.exists(self.settings_path):
            try:
                with open(self.settings_path, "r", encoding="utf-8") as f:
                    return json.load(f)
            except Exception:
                pass
        return {}

    def save_settings(self, data: dict):
        try:
            with open(self.settings_path, "w", encoding="utf-8") as f:
                json.dump(data, f, ensure_ascii=False, indent=2)
        except Exception:
            pass

    def init_autostart(self):
        cfg = self.load_settings()
        if not cfg.get("autostart_init") and getattr(sys, "frozen", False):
            if set_autostart(True):
                cfg["autostart_init"] = True
                self.save_settings(cfg)
        elif is_autostart_enabled():
            set_autostart(True)

    def start_tray_icon(self):
        def on_open(icon, item):
            self.ui_queue.put(("show_window", None))

        def on_toggle_auto(icon, item):
            self.ui_queue.put(("toggle_autostart", None))

        def on_exit(icon, item):
            self.ui_queue.put(("exit_app", None))

        menu = pystray.Menu(
            pystray.MenuItem("Открыть окно", on_open, default=True),
            pystray.MenuItem(
                lambda item: f"Автозапуск с Windows: {'ВКЛ' if self.autostart_var.get() else 'ВЫКЛ'}",
                on_toggle_auto
            ),
            pystray.Menu.SEPARATOR,
            pystray.MenuItem("Выход (выключить)", on_exit)
        )
        self.tray_icon = pystray.Icon(
            "LANStudent",
            create_tray_icon_image("#22c55e"),
            f"LAN Student v{APP_VERSION}",
            menu
        )
        threading.Thread(target=self.tray_icon.run, daemon=True).start()

    def hide_to_tray(self):
        self.root.withdraw()
        if not self.tray_notified:
            self.tray_notified = True
            self.show_toast("LAN Student свёрнут в значок справа возле часов (в трей).")

    def show_window(self):
        self.root.deiconify()
        self.root.state("normal")
        self.root.lift()
        self.root.focus_force()

    def toggle_autostart(self, from_checkbox=False):
        new_state = self.autostart_var.get() if from_checkbox else (not self.autostart_var.get())
        if set_autostart(new_state):
            self.autostart_var.set(new_state)
            self.log(f"Автозапуск при включении ПК: {'ВКЛ' if new_state else 'ВЫКЛ'}")
        else:
            self.autostart_var.set(is_autostart_enabled())
            self.log("Не удалось изменить параметр автозапуска.")

    def build_ui(self):
        header = tk.Frame(self.root, bg="#1e293b", pady=10, padx=14)
        header.pack(fill=tk.X)

        tk.Label(
            header, text=f"🖥️ Режим студента (v{APP_VERSION})",
            bg="#1e293b", fg="#f8fafc", font=("Segoe UI", 13, "bold")
        ).pack(side=tk.LEFT)

        self.status_badge = tk.Label(
            header, text="🟢 Ожидание", bg="#1e293b", fg="#4ade80",
            font=("Segoe UI", 10, "bold")
        )
        self.status_badge.pack(side=tk.RIGHT)

        info_box = tk.Frame(self.root, bg="#1e293b", padx=12, pady=10)
        info_box.pack(fill=tk.X, padx=14, pady=(10, 8))

        tk.Label(
            info_box, text=f"Имя компьютера: {socket.gethostname()}",
            bg="#1e293b", fg="#cbd5e1", font=("Segoe UI", 10)
        ).pack(anchor="w")

        ip_row = tk.Frame(info_box, bg="#1e293b")
        ip_row.pack(fill=tk.X, pady=(6, 4))

        self.main_ip = self.ips[0]
        tk.Label(
            ip_row, text=f"IP: {', '.join(self.ips)}",
            bg="#1e293b", fg="#60a5fa", font=("Segoe UI", 11, "bold")
        ).pack(side=tk.LEFT)

        tk.Button(
            ip_row, text="Копировать IP", command=self.copy_ip,
            bg="#2563eb", fg="white", relief=tk.FLAT, font=("Segoe UI", 9, "bold"),
            padx=8, pady=2, cursor="hand2"
        ).pack(side=tk.RIGHT)

        tk.Checkbutton(
            info_box, text="🚀 Запускать автоматически при включении ПК (в трей)",
            variable=self.autostart_var,
            command=lambda: self.toggle_autostart(from_checkbox=True),
            bg="#1e293b", fg="#e2e8f0", selectcolor="#0f172a",
            activebackground="#1e293b", activeforeground="#e2e8f0",
            font=("Segoe UI", 9, "bold"), cursor="hand2"
        ).pack(anchor="w", pady=(4, 0))

        fw_row = tk.Frame(self.root, bg="#0f172a")
        fw_row.pack(fill=tk.X, padx=14, pady=(0, 6))
        tk.Button(
            fw_row, text="🛡️ Открыть порты",
            command=self.open_firewall_ports,
            bg="#0284c7", fg="white", relief=tk.FLAT, font=("Segoe UI", 9, "bold"),
            padx=10, pady=4, cursor="hand2"
        ).pack(side=tk.LEFT)

        tk.Button(
            fw_row, text="🔄 Обновить (GitHub)",
            command=self.check_github_update,
            bg="#7c3aed", fg="white", relief=tk.FLAT, font=("Segoe UI", 9, "bold"),
            padx=10, pady=4, cursor="hand2"
        ).pack(side=tk.LEFT, padx=6)

        tk.Button(
            fw_row, text="📋 Копировать лог", command=self.copy_log,
            bg="#334155", fg="white", relief=tk.FLAT, font=("Segoe UI", 9),
            padx=10, pady=4, cursor="hand2"
        ).pack(side=tk.RIGHT)

        tk.Label(
            self.root, text="Проверочный лог событий:", bg="#0f172a", fg="#94a3b8",
            font=("Segoe UI", 9)
        ).pack(anchor="w", padx=14)

        self.log_text = tk.Text(
            self.root, height=9, bg="#020617", fg="#e2e8f0",
            font=("Consolas", 9), relief=tk.FLAT, padx=8, pady=6, state=tk.DISABLED
        )
        self.log_text.pack(fill=tk.BOTH, expand=True, padx=14, pady=(4, 10))

        bottom = tk.Frame(self.root, bg="#0f172a")
        bottom.pack(fill=tk.X, padx=14, pady=(0, 12))

        tk.Button(
            bottom, text="Скрыть в трей (возле часов)", command=self.hide_to_tray,
            bg="#334155", fg="white", relief=tk.FLAT, font=("Segoe UI", 10),
            padx=14, pady=5, cursor="hand2"
        ).pack(side=tk.LEFT)

        tk.Button(
            bottom, text="Выключить агента", command=self.on_exit,
            bg="#dc2626", fg="white", relief=tk.FLAT, font=("Segoe UI", 10, "bold"),
            padx=14, pady=5, cursor="hand2"
        ).pack(side=tk.RIGHT)

    def get_saved_repo(self):
        return self.load_settings().get("github_repo", DEFAULT_GITHUB_REPO)

    def save_repo(self, repo: str):
        cfg = self.load_settings()
        cfg["github_repo"] = repo
        self.save_settings(cfg)

    def check_github_update(self):
        repo = (self.get_saved_repo() or DEFAULT_GITHUB_REPO).strip()
        if "/" not in repo:
            repo = simpledialog.askstring(
                "Обновление с GitHub",
                "Укажите репозиторий (например, username/lan-control):",
                initialvalue=DEFAULT_GITHUB_REPO,
                parent=self.root
            )
            if not repo or "/" not in repo.strip():
                return
            repo = repo.strip()
            self.save_repo(repo)
        self.log(f"Проверка обновлений на GitHub ({repo})...")

        def worker():
            try:
                url = f"https://api.github.com/repos/{repo}/releases/latest"
                req = urllib.request.Request(url, headers={"User-Agent": "LANStudentUpdater"})
                with urllib.request.urlopen(req, timeout=8) as resp:
                    data = json.loads(resp.read().decode("utf-8"))

                tag = data.get("tag_name", "0.0.0")
                if parse_ver(tag) <= parse_ver(APP_VERSION):
                    self.root.after(0, lambda: messagebox.showinfo(
                        "Обновлений нет", f"У вас уже последняя версия ({APP_VERSION})."
                    ))
                    return

                asset_url = None
                for a in data.get("assets", []):
                    if a.get("name", "").lower() == "student_agent.exe":
                        asset_url = a.get("browser_download_url")
                        break

                if not asset_url:
                    self.root.after(0, lambda: messagebox.showwarning(
                        "Файл не найден", f"Найдена версия {tag}, но к релизу не прикреплён student_agent.exe."
                    ))
                    return

                def ask_install():
                    if not messagebox.askyesno(
                        "Доступно обновление",
                        f"Доступна версия {tag} (сейчас {APP_VERSION}).\nСкачать и обновить сейчас?"
                    ):
                        return
                    self.download_and_replace(asset_url)

                self.root.after(0, ask_install)
            except Exception as e:
                self.log(f"Ошибка проверки GitHub: {e}")
                self.root.after(0, lambda err=e: messagebox.showerror("Ошибка", f"Не удалось проверить GitHub:\n{err}"))

        threading.Thread(target=worker, daemon=True).start()

    def download_and_replace(self, asset_url: str):
        if not getattr(sys, "frozen", False):
            messagebox.showinfo("Режим Python", "Автозамена работает для собранного student_agent.exe.")
            return

        self.log("Скачивание новой версии student_agent.exe...")

        def worker():
            try:
                cur_exe = os.path.abspath(sys.executable)
                new_exe = os.path.join(self.app_dir, "student_agent_new.exe")
                req = urllib.request.Request(asset_url, headers={"User-Agent": "LANStudentUpdater"})
                with urllib.request.urlopen(req, timeout=30) as r, open(new_exe, "wb") as out:
                    out.write(r.read())

                bat = os.path.join(tempfile.gettempdir(), "update_student.bat")
                with open(bat, "w", encoding="utf-8") as f:
                    f.write(
                        f'@echo off\n'
                        f'timeout /t 2 /nobreak >nul\n'
                        f'move /Y "{new_exe}" "{cur_exe}"\n'
                        f'start "" "{cur_exe}"\n'
                        f'del "%~f0"\n'
                    )
                subprocess.Popen(["cmd", "/c", bat], creationflags=0x08000000)
                self.root.after(0, self.on_exit)
            except Exception as e:
                self.log(f"Ошибка обновления: {e}")

        threading.Thread(target=worker, daemon=True).start()

    def open_firewall_ports(self):
        if sys.platform != "win32":
            return
        bat_path = os.path.join(tempfile.gettempdir(), "lan_fw_student.bat")
        log_path = os.path.join(tempfile.gettempdir(), "lan_fw_student.log")
        exe_path = os.path.abspath(sys.executable)
        try:
            with open(bat_path, "w", encoding="utf-8") as f:
                f.write(
                    f'@echo off\nchcp 65001 >nul\n(\n'
                    f'  netsh advfirewall firewall delete rule name="LANStudent_TCP"\n'
                    f'  netsh advfirewall firewall delete rule name="LANStudent_UDP"\n'
                    f'  netsh advfirewall firewall delete rule name="LANStudent_App"\n'
                    f'  netsh advfirewall firewall add rule name="LANStudent_TCP" dir=in action=allow protocol=TCP localport={TCP_PORT} profile=any\n'
                    f'  netsh advfirewall firewall add rule name="LANStudent_UDP" dir=in action=allow protocol=UDP localport={UDP_PORT} profile=any\n'
                    f'  netsh advfirewall firewall add rule name="LANStudent_App" dir=in action=allow program="{exe_path}" profile=any\n'
                    f'  netsh advfirewall firewall add rule name="LANStudent_App_Out" dir=out action=allow program="{exe_path}" profile=any\n'
                    f') > "{log_path}" 2>&1\n'
                )
            ret = ctypes.windll.shell32.ShellExecuteW(None, "runas", bat_path, None, None, 0)
            if ret > 32:
                self.log("Открываю порты и приложение в Брандмауэре...")
                self.root.after(2000, lambda: self.read_fw_log(log_path))
        except Exception as e:
            self.log(f"Ошибка настройки Брандмауэра: {e}")

    def read_fw_log(self, log_path: str):
        if os.path.exists(log_path):
            try:
                with open(log_path, "r", encoding="utf-8", errors="ignore") as f:
                    lines = [line.strip() for line in f if line.strip()]
                self.log("Брандмауэр: " + (" | ".join(lines[-4:]) if lines else "выполнено"))
            except Exception:
                pass

    def copy_ip(self):
        self.root.clipboard_clear()
        self.root.clipboard_append(self.main_ip)
        self.log(f"IP {self.main_ip} скопирован.")

    def copy_log(self):
        content = self.log_text.get("1.0", tk.END)
        self.root.clipboard_clear()
        self.root.clipboard_append(content)
        messagebox.showinfo("Лог", "Проверочный лог скопирован в буфер обмена!")

    def log(self, text: str):
        self.ui_queue.put(("log", f"[{time.strftime('%H:%M:%S')}] {text}"))

    def on_exit(self):
        self.running = False
        if self.current_stop:
            self.current_stop.set()
        if self.tray_icon:
            try:
                self.tray_icon.stop()
            except Exception:
                pass
        try:
            self.root.destroy()
        except Exception:
            pass
        os._exit(0)

    def update_lock_clock(self):
        if self.lock_win is not None and self.lock_time_lbl is not None:
            try:
                self.lock_time_lbl.config(text=time.strftime("%H:%M:%S"))
            except Exception:
                pass
        self.root.after(1000, self.update_lock_clock)

    def process_queues(self):
        while not self.ui_queue.empty():
            action, data = self.ui_queue.get()
            if action == "log":
                self.log_text.configure(state=tk.NORMAL)
                self.log_text.insert(tk.END, data + "\n")
                self.log_text.see(tk.END)
                self.log_text.configure(state=tk.DISABLED)
            elif action == "status":
                text, color = data
                self.status_badge.configure(text=text, fg=color)
                if self.tray_icon:
                    try:
                        dot = "#ef4444" if self.is_locked else ("#3b82f6" if self.admin_connected else "#22c55e")
                        self.tray_icon.icon = create_tray_icon_image(dot)
                    except Exception:
                        pass
            elif action == "show_window":
                self.show_window()
            elif action == "toggle_autostart":
                self.toggle_autostart(from_checkbox=False)
            elif action == "exit_app":
                self.on_exit()
            elif action == "msg":
                if isinstance(data, dict):
                    self.show_modern_message(data.get("text", ""), data.get("title", "💬 Сообщение администратора"))
                else:
                    self.show_modern_message(str(data), "💬 Сообщение администратора")
            elif action == "toast":
                self.show_toast(data)
            elif action == "paste_text":
                self.paste_unicode(data)
            elif action == "lock":
                self.open_lock_screen()
            elif action == "unlock":
                self.close_lock_screen()
            elif action == "demo_start":
                self.open_demo_window()
            elif action == "demo_stop":
                self.close_demo_window()

        if self.demo_win is not None and not self.demo_queue.empty():
            jpg = self.demo_queue.get()
            try:
                sw = self.demo_win.winfo_screenwidth()
                sh = self.demo_win.winfo_screenheight() - 36
                img = Image.open(BytesIO(jpg))
                scale = min(sw / img.width, sh / img.height)
                nw, nh = max(1, int(img.width * scale)), max(1, int(img.height * scale))
                img = img.resize((nw, nh), RESAMPLE_FILTER)
                self.demo_photo = ImageTk.PhotoImage(img)
                self.demo_lbl.config(image=self.demo_photo)
            except Exception:
                pass

        self.root.after(20, self.process_queues)

    def paste_unicode(self, text: str):
        try:
            self.root.clipboard_clear()
            self.root.clipboard_append(text)
            self.root.update()
            if pyautogui:
                pyautogui.hotkey("ctrl", "v")
        except Exception as e:
            self.log(f"Ошибка ввода текста: {e}")

    def show_modern_message(self, text: str, title: str = "💬 Сообщение администратора"):
        win = tk.Toplevel(self.root)
        win.title(title)
        win.configure(bg="#111827")
        win.attributes("-topmost", True)
        win.resizable(False, False)

        w, h = 440, 220
        sw = win.winfo_screenwidth()
        sh = win.winfo_screenheight()
        win.geometry(f"{w}x{h}+{(sw - w)//2}+{(sh - h)//2}")

        tk.Label(
            win, text=title, bg="#1f2937", fg="#60a5fa",
            font=("Segoe UI", 12, "bold"), pady=10
        ).pack(fill=tk.X)

        tk.Label(
            win, text=text, bg="#111827", fg="#f9fafb",
            font=("Segoe UI", 11), wraplength=400, justify=tk.CENTER
        ).pack(expand=True, padx=20, pady=15)

        tk.Button(
            win, text="Понятно", command=win.destroy,
            bg="#2563eb", fg="white", activebackground="#1d4ed8",
            relief=tk.FLAT, font=("Segoe UI", 10, "bold"), padx=24, pady=6, cursor="hand2"
        ).pack(pady=(0, 15))
        win.lift()
        win.focus_force()

    def show_toast(self, text: str):
        win = tk.Toplevel(self.root)
        win.overrideredirect(True)
        win.configure(bg="#1e293b")
        win.attributes("-topmost", True)
        w, h = 340, 80
        sw = win.winfo_screenwidth()
        sh = win.winfo_screenheight()
        win.geometry(f"{w}x{h}+{sw - w - 20}+{sh - h - 60}")
        tk.Frame(win, bg="#3b82f6", width=6).pack(side=tk.LEFT, fill=tk.Y)
        tk.Label(
            win, text=text, bg="#1e293b", fg="#f8fafc",
            font=("Segoe UI", 10), wraplength=300, justify=tk.LEFT, padx=12
        ).pack(expand=True, fill=tk.BOTH)
        win.after(4500, win.destroy)

    def open_lock_screen(self):
        self.is_locked = True
        if self.tray_icon:
            try:
                self.tray_icon.icon = create_tray_icon_image("#ef4444")
            except Exception:
                pass
        if self.lock_win is not None:
            return
        self.lock_win = tk.Toplevel(self.root)
        self.lock_win.configure(bg="#0f172a")
        self.lock_win.attributes("-fullscreen", True)
        self.lock_win.attributes("-topmost", True)
        self.lock_win.protocol("WM_DELETE_WINDOW", lambda: None)

        center = tk.Frame(self.lock_win, bg="#0f172a")
        center.pack(expand=True)
        tk.Label(center, text="🔒", bg="#0f172a", fg="#3b82f6", font=("Segoe UI", 64)).pack()
        tk.Label(
            center, text="Экран заблокирован администратором",
            bg="#0f172a", fg="#f8fafc", font=("Segoe UI", 26, "bold"), pady=12
        ).pack()
        tk.Label(
            center, text="Пожалуйста, обратите внимание на преподавателя / экран проектора",
            bg="#0f172a", fg="#94a3b8", font=("Segoe UI", 13)
        ).pack()
        self.lock_time_lbl = tk.Label(
            center, text=time.strftime("%H:%M:%S"),
            bg="#0f172a", fg="#64748b", font=("Segoe UI", 18), pady=20
        )
        self.lock_time_lbl.pack()
        self.lock_win.lift()
        self.lock_win.focus_force()

    def close_lock_screen(self):
        self.is_locked = False
        if self.tray_icon:
            try:
                dot = "#3b82f6" if self.admin_connected else "#22c55e"
                self.tray_icon.icon = create_tray_icon_image(dot)
            except Exception:
                pass
        if self.lock_win is not None:
            try:
                self.lock_win.destroy()
            except Exception:
                pass
            self.lock_win = None
            self.lock_time_lbl = None

    def open_demo_window(self):
        if self.demo_win is not None:
            return
        self.demo_win = tk.Toplevel(self.root)
        self.demo_win.configure(bg="black")
        self.demo_win.attributes("-fullscreen", True)
        self.demo_win.attributes("-topmost", True)
        self.demo_win.protocol("WM_DELETE_WINDOW", lambda: None)

        bar = tk.Frame(self.demo_win, bg="#1d4ed8", height=32)
        bar.pack(fill=tk.X)
        tk.Label(
            bar, text="🔴 Демонстрация экрана администратора",
            bg="#1d4ed8", fg="white", font=("Segoe UI", 10, "bold"), pady=4
        ).pack()

        self.demo_lbl = tk.Label(self.demo_win, bg="black")
        self.demo_lbl.pack(expand=True, fill=tk.BOTH)
        self.demo_win.lift()

    def close_demo_window(self):
        if self.demo_win is not None:
            try:
                self.demo_win.destroy()
            except Exception:
                pass
            self.demo_win = None
            self.demo_lbl = None
            self.demo_photo = None
        while not self.demo_queue.empty():
            try:
                self.demo_queue.get_nowait()
            except Exception:
                break

    def try_reverse_connect(self, teacher_ip: str):
        if self.reverse_trying or self.admin_connected:
            return
        self.reverse_trying = True
        try:
            time.sleep(1.2)
            if self.admin_connected or not self.running:
                return
            self.log(f"Обратное TCP подключение к учителю {teacher_ip}:{TEACHER_REV_PORT}...")
            s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            tune_socket(s)
            s.settimeout(3.0)
            s.connect((teacher_ip, TEACHER_REV_PORT))
            s.settimeout(None)
            if self.current_stop:
                self.current_stop.set()
            stop_ev = threading.Event()
            self.current_stop = stop_ev
            self.handle_admin(s, teacher_ip, stop_ev)
        except Exception as e:
            self.log(f"Обратное TCP к {teacher_ip}:{TEACHER_REV_PORT} не прошло: {e}")
        finally:
            self.reverse_trying = False

    def udp_discovery_server(self):
        udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        udp.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        try:
            udp.bind(("0.0.0.0", UDP_PORT))
        except Exception as e:
            self.log(f"ОШИБКА UDP {UDP_PORT}: {e}")
            return
        while self.running:
            try:
                data, addr = udp.recvfrom(1024)
                if data == b"LANSCHOOL_DISCOVER":
                    info = json.dumps({
                        "name": socket.gethostname(),
                        "locked": self.is_locked
                    }).encode("utf-8")
                    udp.sendto(info, addr)
                    if not self.admin_connected:
                        threading.Thread(
                            target=self.try_reverse_connect,
                            args=(addr[0],),
                            daemon=True
                        ).start()
            except Exception:
                pass

    def tcp_server(self):
        srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        try:
            srv.bind(("0.0.0.0", TCP_PORT))
            srv.listen(5)
            self.log(f"TCP сервер готов на порту {TCP_PORT}.")
        except Exception as e:
            self.log(f"ОШИБКА TCP {TCP_PORT}: {e}")
            self.root.after(0, lambda: messagebox.showerror(
                "Ошибка запуска",
                f"Порт {TCP_PORT} уже занят!\nВозможно, student_agent уже запущен."
            ))
            return

        while self.running:
            try:
                client, addr = srv.accept()
                tune_socket(client)
                if self.current_stop:
                    self.current_stop.set()
                stop_ev = threading.Event()
                self.current_stop = stop_ev
                threading.Thread(
                    target=self.handle_admin,
                    args=(client, addr[0], stop_ev),
                    daemon=True
                ).start()
            except Exception as e:
                self.log(f"Ошибка accept(): {e}")

    def handle_admin(self, sock: socket.socket, admin_ip: str, stop_event: threading.Event):
        self.admin_connected = True
        send_lock = threading.Lock()
        self.high_quality = False
        self.log(f"Подключился администратор: {admin_ip}")
        self.ui_queue.put(("status", (f"🔵 Подключён ({admin_ip})", "#60a5fa")))

        def stream_screen():
            sent_first = False
            try:
                with mss.mss() as sct:
                    monitor = sct.monitors[1] if len(sct.monitors) > 1 else sct.monitors[0]
                    while not stop_event.is_set() and self.running:
                        t0 = time.perf_counter()
                        raw = sct.grab(monitor)
                        img = Image.frombytes("RGB", raw.size, raw.bgra, "raw", "BGRX")

                        if self.high_quality:
                            max_w, qual, target_dt = 1280, 62, 0.032
                        else:
                            max_w, qual, target_dt = 480, 46, 0.065

                        if img.width > max_w:
                            ratio = max_w / img.width
                            img = img.resize((max_w, int(img.height * ratio)), RESAMPLE_FILTER)

                        buf = BytesIO()
                        img.save(buf, format="JPEG", quality=qual)
                        with send_lock:
                            send_packet(sock, b"F", buf.getvalue())
                        if not sent_first:
                            sent_first = True
                            self.log(f"Поток экрана запущен ({len(buf.getvalue())} байт/кадр)")

                        elapsed = time.perf_counter() - t0
                        sleep_t = target_dt - elapsed
                        if sleep_t > 0.002:
                            time.sleep(sleep_t)
            except Exception as e:
                self.log(f"ОШИБКА потока экрана: {e}")
                stop_event.set()

        threading.Thread(target=stream_screen, daemon=True).start()

        try:
            while not stop_event.is_set() and self.running:
                ptype, payload = recv_packet(sock)
                if ptype is None:
                    break
                if ptype == b"C":
                    cmd = json.loads(payload.decode("utf-8"))
                    self.execute_command(cmd)
                elif ptype == b"D":
                    if self.demo_queue.full():
                        try:
                            self.demo_queue.get_nowait()
                        except Exception:
                            pass
                    self.demo_queue.put(payload)
                elif ptype == b"T":
                    self.receive_file(payload)
        except Exception as e:
            self.log(f"Разрыв связи TCP: {e}")
        finally:
            stop_event.set()
            self.admin_connected = False
            self.ui_queue.put(("demo_stop", None))
            self.ui_queue.put(("status", ("🟢 Ожидание", "#4ade80")))
            self.log(f"Администратор {admin_ip} отключился.")
            try:
                sock.close()
            except Exception:
                pass

    def receive_file(self, payload: bytes):
        try:
            hlen = struct.unpack(">I", payload[:4])[0]
            meta = json.loads(payload[4:4 + hlen].decode("utf-8"))
            file_bytes = payload[4 + hlen:]

            save_dir = os.path.join(os.path.expanduser("~"), "Downloads", "FromAdmin")
            os.makedirs(save_dir, exist_ok=True)
            safe_name = os.path.basename(meta.get("name", "file.bin"))
            save_path = os.path.join(save_dir, safe_name)

            with open(save_path, "wb") as f:
                f.write(file_bytes)

            self.log(f"Получен файл: {safe_name}")
            self.ui_queue.put(("toast", f"📁 Получен файл:\n{safe_name}\nПапка: Downloads\\FromAdmin"))
            if meta.get("open") and sys.platform == "win32":
                os.startfile(save_path)
        except Exception as e:
            self.log(f"Ошибка получения файла: {e}")

    def execute_command(self, cmd: dict):
        try:
            action = cmd.get("cmd")
            if action == "msg":
                self.log("Показано сообщение администратора")
                self.ui_queue.put(("msg", {
                    "text": cmd.get("text", ""),
                    "title": cmd.get("title", "💬 Сообщение администратора")
                }))
            elif action == "lock":
                self.log("Экран заблокирован")
                self.ui_queue.put(("lock", None))
            elif action == "unlock":
                self.log("Экран разблокирован")
                self.ui_queue.put(("unlock", None))
            elif action == "demo_start":
                self.log("Начата демонстрация экрана")
                self.ui_queue.put(("demo_start", None))
            elif action == "demo_stop":
                self.log("Демонстрация завершена")
                self.ui_queue.put(("demo_stop", None))
            elif action == "quality":
                self.high_quality = bool(cmd.get("high", False))
            elif action == "url":
                url = cmd.get("url", "")
                self.log(f"Открыта ссылка: {url}")
                webbrowser.open(url)
            elif action == "run":
                target = cmd.get("target", "")
                if target:
                    self.log(f"Запуск: {target}")
                    subprocess.Popen(target, shell=True)
            elif action == "power":
                mode = cmd.get("mode")
                self.log(f"Команда питания: {mode}")
                if sys.platform == "win32":
                    flags = 0x08000000
                    if mode == "shutdown":
                        subprocess.Popen(["shutdown", "/s", "/t", "5"], creationflags=flags)
                    elif mode == "reboot":
                        subprocess.Popen(["shutdown", "/r", "/t", "5"], creationflags=flags)
                    elif mode == "logoff":
                        subprocess.Popen(["shutdown", "/l"], creationflags=flags)
            elif action == "paste_text":
                self.ui_queue.put(("paste_text", cmd.get("text", "")))
            elif pyautogui:
                w, h = pyautogui.size()
                if action == "move":
                    pyautogui.moveTo(int(cmd["x"] * w), int(cmd["y"] * h))
                elif action == "click":
                    pyautogui.click(
                        int(cmd["x"] * w), int(cmd["y"] * h),
                        button=cmd.get("btn", "left"),
                        clicks=cmd.get("clicks", 1)
                    )
                elif action == "scroll":
                    pyautogui.scroll(int(cmd.get("delta", 0)))
                elif action == "key":
                    keysym = cmd.get("keysym", "")
                    char = cmd.get("char", "")
                    special = {
                        "Return": "enter", "BackSpace": "backspace", "Tab": "tab",
                        "Escape": "escape", "Delete": "delete", "space": "space",
                        "Up": "up", "Down": "down", "Left": "left", "Right": "right",
                        "Home": "home", "End": "end", "Prior": "pageup", "Next": "pagedown"
                    }
                    if keysym in special:
                        pyautogui.press(special[keysym])
                    elif char and len(char) == 1:
                        if ord(char) < 128 and char.isprintable():
                            pyautogui.write(char)
                        elif char.isprintable():
                            self.ui_queue.put(("paste_text", char))
        except Exception as e:
            self.log(f"Ошибка команды {cmd.get('cmd')}: {e}")


if __name__ == "__main__":
    StudentAgent()