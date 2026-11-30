#!/usr/bin/env python3
"""Simulated ESP32 for testing the IoT hub without hardware (Unity app or desktop app).

Speaks the hub's protocol from Assets/Scripts/Iot/Core/IotProtocol.cs:
  "VRC1 <hmac-sha256-hex of json | ->\\n<json>" over UDP, register -> reg_ack, heartbeats, cmd -> ack.

  python3 fake_iot_device.py                       # lamp, hub on 127.0.0.1:4200, key from vr_command.json
  python3 fake_iot_device.py --hub 192.168.1.20:4200 --id fan1 --kind fan

Then approve the device in the app (IoT panel) and use its controls.
"""
import argparse, hashlib, hmac, json, os, socket, sys, time

KINDS = {
    "lamp": dict(name="Sahte lamba", type="light", qr="sahte_lamba",
                 commands=[{"id": "power", "label": "Güç", "type": "toggle"},
                           {"id": "bright", "label": "Parlaklık", "type": "slider", "min": 0, "max": 100, "step": 10, "unit": "%"},
                           {"id": "color", "label": "Renk", "type": "enum", "options": ["beyaz", "sarı", "mavi"]},
                           {"id": "blink", "label": "Yanıp sön", "type": "button"}],
                 state={"power": False, "bright": 50.0, "color": "beyaz", "temp_c": 24.5}),
    "fan": dict(name="Sahte vantilatör", type="fan", qr="sahte_fan",
                commands=[{"id": "power", "label": "Güç", "type": "toggle"},
                          {"id": "speed", "label": "Hız", "type": "enum", "options": ["düşük", "orta", "yüksek"]}],
                state={"power": False, "speed": "düşük"}),
}


def find_key():
    here = os.path.dirname(os.path.abspath(__file__))
    for p in [os.path.join(here, "..", "..", "Assets", "StreamingAssets", "vr_command.json"), "vr_command.json"]:
        if os.path.exists(p):
            with open(p, encoding="utf-8") as f:
                return json.load(f).get("iot", {}).get("sharedKey", "")
    return ""


def frame(key, msg):
    js = json.dumps(msg, ensure_ascii=False, separators=(",", ":"))
    sig = hmac.new(key.encode(), js.encode(), hashlib.sha256).hexdigest() if key else "-"
    return f"VRC1 {sig}\n{js}".encode()


def unframe(key, data):
    s = data.decode("utf-8", "replace")
    head, _, js = s.partition("\n")
    if not head.startswith("VRC1 "):
        return None
    sig = head[5:].strip()
    if key and sig != "-" and not hmac.compare_digest(sig, hmac.new(key.encode(), js.encode(), hashlib.sha256).hexdigest()):
        print("! bad signature from hub (different key?)")
        return None
    return json.loads(js)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--hub", default="127.0.0.1:4200")
    ap.add_argument("--key", default=None, help="shared key (default: iot.sharedKey from vr_command.json)")
    ap.add_argument("--id", default=None)
    ap.add_argument("--kind", choices=KINDS, default="lamp")
    ap.add_argument("--hb", type=int, default=2000, help="heartbeat interval ms")
    ap.add_argument("--seconds", type=float, default=0, help="exit after this long (0 = run until Ctrl+C)")
    a = ap.parse_args()
    key = a.key if a.key is not None else find_key()
    host, port = a.hub.rsplit(":", 1)
    hub = (host, int(port))
    spec = KINDS[a.kind]
    dev_id = a.id or f"fake-{a.kind}"
    state = dict(spec["state"])

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.bind(("0.0.0.0", 0))
    sock.settimeout(0.2)

    def send(msg):
        sock.sendto(frame(key, msg), hub)

    def register():
        send({"t": "register", "id": dev_id, "name": spec["name"], "type": spec["type"], "fw": "fake-1.0",
              "qr": spec["qr"], "hb": a.hb, "commands": spec["commands"], "state": state})

    print(f"{dev_id}: hub {hub[0]}:{hub[1]}, key {'set' if key else 'EMPTY (unsigned)'}, QR '{spec['qr']}'")
    register()
    next_hb = time.time() + a.hb / 1000
    end = time.time() + a.seconds if a.seconds > 0 else None
    try:
        while end is None or time.time() < end:
            try:
                data, _ = sock.recvfrom(4096)
                msg = unframe(key, data)
            except socket.timeout:
                msg = None
            if msg:
                t = msg.get("t")
                if t == "reg_ack":
                    print(f"reg_ack: {msg.get('status')} {msg.get('msg', '')}")
                elif t == "unknown":
                    register()
                elif t == "cmd":
                    cmd, ref = msg.get("cmd"), msg.get("ref")
                    if "value" in msg:
                        state[cmd] = msg["value"]
                    print(f"cmd {cmd} = {msg.get('value', '(button)')}")
                    send({"t": "ack", "id": dev_id, "ref": ref, "ok": True, "state": state})
            if time.time() >= next_hb:
                next_hb = time.time() + a.hb / 1000
                state["temp_c"] = round(state.get("temp_c", 24.0) + 0.1, 1) if "temp_c" in state else None
                state = {k: v for k, v in state.items() if v is not None}
                send({"t": "hb", "id": dev_id, "state": state})
    except KeyboardInterrupt:
        pass
    send({"t": "bye", "id": dev_id})


if __name__ == "__main__":
    sys.exit(main())
