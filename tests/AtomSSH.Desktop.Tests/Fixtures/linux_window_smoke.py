"""Launch the published Linux app on the supplied X display and close its own window."""
import ctypes as c
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time


def xlib():
    lib = c.CDLL("libX11.so.6")
    display = c.c_void_p
    xid = c.c_ulong

    def bind(name, result, *args):
        fn = getattr(lib, name)
        fn.restype = result
        fn.argtypes = list(args)

    bind("XOpenDisplay", display, c.c_char_p)
    bind("XDefaultRootWindow", xid, display)
    bind("XQueryTree", c.c_int, display, xid, c.POINTER(xid), c.POINTER(xid),
         c.POINTER(c.POINTER(xid)), c.POINTER(c.c_uint))
    bind("XFetchName", c.c_int, display, xid, c.POINTER(c.c_void_p))
    bind("XInternAtom", xid, display, c.c_char_p, c.c_int)
    bind("XGetWindowProperty", c.c_int, display, xid, xid, c.c_long, c.c_long,
         c.c_int, xid, c.POINTER(xid), c.POINTER(c.c_int), c.POINTER(xid), c.POINTER(xid),
         c.POINTER(c.c_void_p))
    bind("XSendEvent", c.c_int, display, xid, c.c_int, c.c_long, c.c_void_p)
    bind("XFlush", c.c_int, display)
    bind("XFree", c.c_int, c.c_void_p)
    bind("XCloseDisplay", c.c_int, display)
    return lib


def find_window(x, display, pid):
    xid = c.c_ulong
    pending = [x.XDefaultRootWindow(display)]
    pid_atom = x.XInternAtom(display, b"_NET_WM_PID", 0)
    while pending:
        window = pending.pop()
        name = c.c_void_p()
        if x.XFetchName(display, window, c.byref(name)) and name:
            try:
                title = c.string_at(name)
            finally:
                x.XFree(name)
            if title == b"AtomSSH":
                data = c.c_void_p()
                atom, fmt, count, after = xid(), c.c_int(), xid(), xid()
                x.XGetWindowProperty(display, window, pid_atom, 0, 1, False, 0,
                                     c.byref(atom), c.byref(fmt), c.byref(count), c.byref(after), c.byref(data))
                if data:
                    try:
                        if fmt.value == 32 and count.value and c.cast(data, c.POINTER(xid))[0] == pid:
                            return window
                    finally:
                        x.XFree(data)
        root, parent = xid(), xid()
        children, n = c.POINTER(xid)(), c.c_uint()
        if x.XQueryTree(display, window, c.byref(root), c.byref(parent), c.byref(children), c.byref(n)) and children:
            pending.extend(children[:n.value])
            x.XFree(children)
    return None


def smoke(binary):
    x = xlib()
    display = x.XOpenDisplay(None)
    if not display:
        raise RuntimeError("No X display")
    try:
        with tempfile.TemporaryDirectory(prefix="AtomSSH-Linux-") as folder:
            app = subprocess.Popen([binary], env={**os.environ, "AtomSSH__DataDirectory": folder, "XDG_DATA_HOME": str(Path(folder) / "xdg-data")})
            try:
                for _ in range(200):
                    if app.poll() is not None:
                        raise RuntimeError(f"Exited before opening a window: {app.returncode}")
                    window = find_window(x, display, app.pid)
                    if window:
                        break
                    time.sleep(0.1)
                else:
                    raise RuntimeError("The application did not expose its main window")
                # XClientMessageEvent is aligned to native Xlib word boundaries.
                class Message(c.Structure):
                    _fields_ = [("type", c.c_int), ("serial", c.c_ulong), ("synthetic", c.c_int),
                                ("display", c.c_void_p), ("window", c.c_ulong), ("message", c.c_ulong),
                                ("format", c.c_int), ("data", c.c_long * 5)]

                buf = (c.c_long * 24)()
                event = Message.from_buffer(buf)
                event.type, event.display, event.window, event.format = 33, display, window, 32
                event.message = x.XInternAtom(display, b"WM_PROTOCOLS", 0)
                event.data[0] = x.XInternAtom(display, b"WM_DELETE_WINDOW", 0)
                x.XSendEvent(display, window, False, 0, c.byref(buf))
                x.XFlush(display)
                if app.wait(timeout=20) != 0:
                    raise RuntimeError("Abnormal exit from the published application")
                print("Linux native window opened and closed normally")
            finally:
                if app.poll() is None:
                    app.terminate()
                    app.wait(timeout=5)
    finally:
        x.XCloseDisplay(display)


if __name__ == "__main__":
    smoke(str(Path(sys.argv[1]).resolve()))
