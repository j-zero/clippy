import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';

const APP = 'org.clippy.App';

// Reports class, title and process of the active window to Clippy while it is running. Does nothing else.
export default class ClippyExtension extends Extension {
    enable() {
        this._running = false;
        this._window = null;
        this._name = Gio.bus_watch_name(Gio.BusType.SESSION, APP, Gio.BusNameWatcherFlags.NONE,
            () => { this._running = true; this._report(); },
            () => { this._running = false; });
        this._focus = global.display.connect('notify::focus-window', () => this._follow());
        this._follow();
    }

    disable() {
        Gio.bus_unwatch_name(this._name);
        global.display.disconnect(this._focus);
        this._release();
    }

    _release() {
        if (this._window)
            this._signals.forEach(id => this._window.disconnect(id));
        this._window = null;
    }

    _follow() {
        const window = global.display.focus_window;
        if (window === this._window)
            return;
        this._release();
        if (!window)
            return;
        this._window = window;
        this._signals = [
            window.connect('notify::title', () => this._report()),
            window.connect('unmanaging', () => this._release()),
        ];
        this._report();
    }

    _report() {
        if (!this._running || !this._window)
            return;
        const text = [this._window.get_wm_class() ?? '', this._window.get_title() ?? '', String(this._window.get_pid())];
        Gio.DBus.session.call(APP, '/org/clippy/App', APP, 'ActiveWindow', new GLib.Variant('(sss)', text),
            null, Gio.DBusCallFlags.NO_AUTO_START, 1000, null, null);
    }
}
