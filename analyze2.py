from PIL import Image
from collections import Counter

def palette(path, n=10):
    im = Image.open(path).convert('RGB')
    small = im.resize((150,150))
    cnt = Counter(small.getdata())
    return [(f'#{r:02x}{g:02x}{b:02x}', c) for (r,g,b), c in cnt.most_common(n)]

for f in ['examples/main example1.jpg','examples/main example 2.jpg','examples/main example 3.jpg','examples/battery.png','examples/images.jpg','examples/images.png']:
    print('=====', f)
    for c,n in palette(f): print(' ', c, n)
