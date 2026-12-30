"""PDFPatcher OCR protocol v1. No document paths or output files."""
import gc
import hashlib
import json
from pathlib import Path
import struct
import sys


MODELS = {
    "Det": ("PP-OCRv6_det_small.onnx", "090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f"),
    "Cls": ("ch_ppocr_mobile_v2.0_cls_mobile.onnx", "e47acedf663230f8863ff1ab0e64dd2d82b838fceb5957146dab185a89d6215c"),
    "Rec": ("PP-OCRv6_rec_small.onnx", "6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884"),
}
HEADER_MAX = 8 << 20
PNG_MAX = 64 << 20


def offline(event, args):
    if event.startswith("socket.") and event not in ("socket.__new__", "socket.gethostname"):
        raise RuntimeError("offline")


def exact(size):
    data = sys.stdin.buffer.read(size)
    if len(data) != size:
        raise EOFError()
    return data


def receive():
    size, length = struct.unpack("<II", exact(8))
    if not 0 < size <= HEADER_MAX or length > PNG_MAX:
        raise ValueError()
    msg = json.loads(exact(size).decode("utf-8"))
    if msg["v"] != 1 or type(msg["id"]) is not int or not isinstance(msg["job"], str):
        raise ValueError()
    if (msg["type"] == "recognize") != bool(length):
        raise ValueError()
    return msg, exact(length)


def send(request, kind, **body):
    obj = dict(v=1, type=kind, job=request["job"], id=request["id"], **body)
    data = json.dumps(obj, ensure_ascii=False, allow_nan=False, separators=(",", ":")).encode()
    if len(data) > HEADER_MAX:
        raise ValueError()
    sys.stdout.buffer.write(struct.pack("<II", len(data), 0))
    sys.stdout.buffer.write(data)
    sys.stdout.buffer.flush()


def load():
    from rapidocr import RapidOCR
    import cv2
    import numpy as np
    import onnxruntime as ort

    cv2.setNumThreads(1)
    if ort.__version__ != "1.32.0" or "CPUExecutionProvider" not in ort.get_available_providers():
        raise RuntimeError()
    params = {
        "Global.log_level": "error", "Global.max_side_len": 2000, "Global.text_score": 0.5,
        "Det.limit_side_len": 1280, "Det.limit_type": "max", "Rec.rec_batch_num": 1,
        "EngineConfig.onnxruntime.intra_op_num_threads": 4,
        "EngineConfig.onnxruntime.inter_op_num_threads": 1,
        "EngineConfig.onnxruntime.enable_cpu_mem_arena": True,
    }
    for key, (name, digest) in MODELS.items():
        path = Path(sys.executable).parent / "rapidocr" / "models" / name
        if hashlib.sha256(path.read_bytes()).hexdigest() != digest:
            raise ValueError()
        params[key + ".model_path"] = str(path)
    engine = RapidOCR(params=params)
    sample = np.full((128, 512, 3), 255, np.uint8)
    cv2.putText(sample, "TEST 123", (20, 90), cv2.FONT_HERSHEY_SIMPLEX, 2, (0, 0, 0), 3)
    if not engine(sample).txts:
        raise RuntimeError()
    return engine


def recognize(engine, msg, png):
    import cv2
    import numpy as np

    w, h = msg["width"], msg["height"]
    if type(w) is not int or type(h) is not int or not 0 < w <= 10000 or not 0 < h <= 10000 or w*h > 20000000:
        raise ValueError()
    if png[:16] != b"\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR" or struct.unpack(">II", png[16:24]) != (w, h):
        raise ValueError()
    if msg["language"] not in (2052, 1033) or msg["level"] != "line":
        return dict(status="unsupported", code="capability", lines=[])
    image = cv2.imdecode(np.frombuffer(png, np.uint8), cv2.IMREAD_COLOR | cv2.IMREAD_IGNORE_ORIENTATION)
    if image is None or image.shape[:2] != (h, w):
        raise ValueError()
    result = engine(image)
    lines = []
    if result.txts:
        for text, box, score in zip(result.txts, result.boxes, result.scores, strict=True):
            if np.ptp(box[:, 1]) > np.ptp(box[:, 0]) * 1.5:
                return dict(status="unsupported", code="direction", lines=[])
            lines.append(dict(text=text, quad=box.flatten().tolist(), score=float(score), direction="horizontal"))
    if len(lines) > 10000 or sum(len(line["text"]) for line in lines) > 1000000:
        raise ValueError()
    return dict(status="ok" if lines else "empty", lines=lines)


def main():
    sys.addaudithook(offline)
    hello, _ = receive()
    if hello["type"] != "hello" or hello["id"] != 0 or not hello["job"]:
        raise ValueError()
    engine = load()
    send(hello, "ready", provider="CPUExecutionProvider", engine="3.10.1", parameters=1,
         languages=[2052, 1033], models=[pair[1] for pair in MODELS.values()])
    last = 0
    while True:
        msg, png = receive()
        if msg["job"] != hello["job"] or msg["id"] != last + 1:
            raise ValueError()
        last = msg["id"]
        if msg["type"] in ("shutdown", "cancel"):
            send(msg, "closed")
            return
        if msg["type"] != "recognize":
            raise ValueError()
        try:
            body = recognize(engine, msg, png)
        except Exception:
            body = dict(status="failed", code="recognition", lines=[])
        del png
        gc.collect(2)
        send(msg, "result", width=msg["width"], height=msg["height"], **body)
        del body


if __name__ == "__main__":
    try:
        main()
    except Exception:
        sys.stderr.write("OCR worker stopped\n")
        sys.exit(1)
