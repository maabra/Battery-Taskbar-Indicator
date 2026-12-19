from PIL import Image
from collections import Counter
import os

def ascii_view(path, cols=100):
    im = Image.open(path).convert('RGB')
    w, h = im.size
    rows = max(1, int(cols * h / w / 2.1))
    small = im.resize((cols, rows), Image.LANCZOS)
    chars = '@%#*+=-:. '
    px = small.load()
    out = []
    for y in range(rows):
        line = ''
        for x in range(cols):
            r,g,b = px[x,y]
            lum = (0.299*r+0.587*g+0.114*b)/255
            line += chars[int((1-lum)*(len(chars)-1))]
        out.append(line)
    return '\n'.join(out)

def palette(path, n=12):
    im = Image.open(path).convert('RGB')
    small = im.resize((150,150))
    cnt = Counter(small.getdata())
    return [(f'#{r:02x}{g:02x}{b:02x}', c) for (r,g,b), c in cnt.most_common(n)]

f = 'examples/main example.jpg'
print('=== PALETTE ===')
for c, n in palette(f): print(c, n)
print('=== ASCII ===')
print(ascii_view(f, 110))
