"""Rebuild the 60 extended fixtures and 16 held-out templates from drawing instructions."""
import os
from pathlib import Path
import random
import sys
from xml.etree import ElementTree as ET

from PIL import Image, ImageDraw, ImageFont


ROOT = Path(sys.argv[1])
FONTS = Path(os.environ["SystemRoot"]) / "Fonts"


def draw(group, i):
    name = f"{group}{i:02}"
    held = group == "new"
    dpi = 300
    size = [28, 36, 44, 52][i % 4]
    fonts = ["arial.ttf", "times.ttf", "consola.ttf"] if group == "en" else ["msyh.ttc", "simhei.ttf", "simsun.ttc"]
    date, amount, code = f"2026-{i+1:02}-{10+i:02}", f"{i+1},23{i%10}.5{i%10}", f"AB-{2020+i}-{189+i:04}"
    fields = [date, amount, code]
    rows = [f"第 {i+1} 页 PDF Patcher 版本 2.0", f"日期 Date {date}", f"合计 {amount} 元", f"订单号 {code}"]
    if held:
        size = [25, 33, 41, 49][i % 4]
        fonts = ["calibri.ttf", "verdana.ttf", "Deng.ttf", "simkai.ttf"]
        fields = [f"ZX-{9173+i}-42", f"{178+i}.95", f"2025/08/{i+12}"]
        a, b, c = fields
        rows = ([f"Reference {a} confirmed", f"Payment USD {b} due", f"{c} Delivery date", f"Page {i+1} of 16"]
                if i < 8 else [f"发货单 {a} 已复核", f"应收人民币 {b} 元", f"{c} 预计到货", f"第 {i+1} 页 资料存档"])
    elif group == "zh":
        rows = ["第一章 文档管理与书签编辑", "扫描文件的图像处理方法", "请核对发票号码和付款日期", "清晰文字测试 金额合计",
                f"日期 {date}", f"合计 {amount} 元", f"编号 {code}"]
    elif group == "en":
        rows = [f"Chapter {i+1} Search and copy text", f"Date {date}", f"Total {amount} USD", f"Invoice No. {code}"]
    elif group == "dist" and i >= 9:
        dpi = [150, 300, 600][i - 9]
        size = dpi // 8
    elif group == "ctrl" and i < 2:
        rows = []
    elif group == "layout":
        size = 36
        rows = {2: ["第一章 ............ 12", "第二章 ............ 26"], 3: list("图像处理方法"),
                5: ["文档管理", "与书签编辑"], 6: rows[:2] * 2}.get(i, rows)

    font = ImageFont.truetype(str(FONTS / fonts[i // 4]), size)
    w = 10001 if name == "ctrl03" else 1600
    image = Image.new("RGB", (w, 850), (245, 247, 249) if held else "white")
    pen = ImageDraw.Draw(image)
    color = (24, 40, 78) if held else {"dist05": (180, 180, 180), "dist08": "blue"}.get(name, "black")
    truth = ET.Element("绘制真值", 宽=str(w))
    for j, row in enumerate(rows):
        x, y = 45, 40 + 100*j
        if held:
            x, y = 80 + 75*((i+j) % 5), 80 + j*155
        elif group == "layout":
            if i in (0, 4):
                x += 750 * (j // 2)
                y = 50 + (j % 2)*160 + (300 if i == 4 and j >= 2 else 0)
            elif i == 1:
                pen.rectangle((30, y-10, 800, y+75), outline="black", width=2)
            elif i == 5:
                x, y = x+j*145, 50
            elif i == 7:
                x += 850
        rect = pen.textbbox((x, y), row, font=font)
        pen.text((x, y), row, font=font, fill=color)
        line = ET.SubElement(truth, "内容", truth=" ".join(map(str, rect)), 文本=row)
        for field in fields:
            if field in row:
                start = row.index(field)
                ET.SubElement(line, "field", value=field, x=str(x + font.getlength(row[:start])),
                              r=str(x + font.getlength(row[:start + len(field)])))
    if group == "dist":
        if i <= 4:
            image = image.rotate([-90, 180, 90, 5, -5][i], expand=True, fillcolor="white")
        elif i == 6:
            rng = random.Random(23)
            for _ in range(24000):
                pen.point((rng.randrange(w), rng.randrange(850)), fill="black")
        elif i == 7:
            image = image.convert("1")
    if name == "ctrl01":
        pen.ellipse((100, 100, 500, 500), fill="orange")
    dest = ROOT / ("opt/samples" if held else "extra") / name
    image.save(dest.with_suffix(".png"), **({} if held else {"dpi": (dpi, dpi)}))
    dest.with_suffix(".gt.txt").write_bytes("\n".join(rows).encode())
    if group in ("zh", "en", "mix", "new"):
        xml = ROOT / ("opt/unseen" if held else "opt/q1280") / (name + ".xml")
        ET.ElementTree(truth).write(xml, encoding="utf-8")


for folder in ("extra", "opt/samples", "opt/unseen", "opt/q1280"):
    (ROOT / folder).mkdir(parents=True, exist_ok=True)
for category, count in (("zh", 12), ("en", 12), ("mix", 12), ("layout", 8), ("dist", 12), ("ctrl", 4), ("new", 16)):
    for index in range(count):
        draw(category, index)
