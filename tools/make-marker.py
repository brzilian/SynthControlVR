"""Makes docs/sy55-marker.pdf: the QR marker for the SY55, exactly 6 cm wide. Needs: pip install segno reportlab"""
import segno
from reportlab.lib.pagesizes import letter
from reportlab.lib.units import cm
from reportlab.pdfgen import canvas

TEXT, SIZE, BORDER = "SCVR:SY55", 6 * cm, 1 * cm  # the text is also in SynthAnchor.cs

qr = segno.make(TEXT, error="h", micro=False, boost_error=False)
rows = [list(r) for r in qr.matrix]
n, cell = len(rows), SIZE / len(rows)
w, h = letter
c = canvas.Canvas("docs/sy55-marker.pdf", pagesize=letter)
c.setTitle("SY55 marker")
x, y = (w - SIZE) / 2, h - 5 * cm - SIZE
for r, row in enumerate(rows):
    for k, dark in enumerate(row):
        if dark:  # a hair of overlap, so that no white lines show between the squares
            c.rect(x + k * cell, y + SIZE - (r + 1) * cell, cell + 0.05, cell + 0.05, stroke=0, fill=1)
c.setLineWidth(0.4)
c.setDash(3, 3)
c.rect(x - BORDER, y - BORDER, SIZE + 2 * BORDER, SIZE + 2 * BORDER)
c.setDash()
c.setFont("Helvetica-Bold", 13)
c.drawCentredString(w / 2, h - 2.6 * cm, "SY55 marker for SynthControlVR")
c.setFont("Helvetica", 11)
ry = y - BORDER - 1.6 * cm
c.setLineWidth(1)
c.line(x, ry, x + SIZE, ry)
for i in range(7):
    c.line(x + i * cm, ry, x + i * cm, ry + (0.35 if i in (0, 6) else 0.2) * cm)
c.drawCentredString(w / 2, ry - 0.6 * cm, "This line must measure 6.0 cm. If not, print again at 100% (actual size).")
for i, line in enumerate([
    "1. Print on plain matte paper. Glossy paper or tape reflects light and hides the code.",
    "2. Cut along the dashed line. The white border is part of the marker.",
    "3. Stick it flat on the SY55's top panel, where your hands and the display don't cover it.",
    "    Use removable tape on the white border only.",
    "4. Don't move it afterwards. If you do, press Touch corners in the app again."]):
    c.drawString(3.2 * cm, ry - 2.2 * cm - i * 0.65 * cm, line)
c.save()
print("version", qr.version, "modules", n)
