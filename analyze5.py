import cv2, numpy as np

def shape_of(path, target_bgr, tol=40, label=''):
    img = cv2.imread(path)
    hsv = cv2.cvtColor(img, cv2.COLOR_BGR2HSV)
    t = np.array(target_bgr)
    dist = np.linalg.norm(img.astype(int)-t, axis=2)
    mask = (dist < tol).astype(np.uint8)*255
    cnts,_ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    print(f'== {label} target={target_bgr} components:')
    cnts = sorted(cnts, key=cv2.contourArea, reverse=True)
    for c in cnts[:6]:
        area = cv2.contourArea(c)
        if area < 60: continue
        x,y,w,h = cv2.boundingRect(c)
        # corner rounding check
        m = np.zeros(mask.shape, np.uint8); cv2.drawContours(m,[c],-1,255,-1)
        corners = [(x,y),(x+w-1,y),(x,y+h-1),(x+w-1,y+h-1)]
        filled = [m[cy,cx]>0 for cx,cy in corners]
        # segment gaps: scan horizontal/vertical line through center
        midrow = m[y+h//2]; segs=[]; inset=0
        prev=False
        for v in midrow:
            cur = v>0
            if cur and not prev: inset+=1
            prev=cur
        print(f'  ({x},{y}) {w}x{h} area={area:.0f} corners_filled={filled} horiz_runs~{inset}')

# main example.jpg - blue accent bars & green
shape_of('examples/main example.jpg', (237,164,112), 35, 'main: blue #70a4ed')
shape_of('examples/main example.jpg', (15,124,16), 40, 'main: green #107c0f')
shape_of('examples/main example.jpg', (0,163,235), 40, 'main: amber #eba300')
# main example1.jpg dark theme colored tiles
shape_of('examples/main example1.jpg', (49,82,28), 25, 'ex1: green tile')
shape_of('examples/main example1.jpg', (26,74,92), 25, 'ex1: amber tile')
shape_of('examples/main example1.jpg', (255,255,255), 20, 'ex1: white text/bars')
# main example 2.jpg dark navy + green
shape_of('examples/main example 2.jpg', (50,81,18), 30, 'ex2: green #125132')
shape_of('examples/main example 2.jpg', (34,25,15), 12, 'ex2: navy panel')
# main example 3.jpg teal/green
shape_of('examples/main example 3.jpg', (173,192,120), 35, 'ex3: teal #78c0ad')
shape_of('examples/main example 3.jpg', (112,173,106), 35, 'ex3: green #6aad70')
# images.png color blocks
shape_of('examples/images.png', (73,178,58), 30, 'png: green block')
shape_of('examples/images.png', (41,36,233), 30, 'png: red block')
# images.jpg column of bars
shape_of('examples/images.jpg', (49,110,63), 30, 'jpg: green bar')
shape_of('examples/images.jpg', (100,175,217), 30, 'jpg: yellow bar')
shape_of('examples/images.jpg', (107,113,189), 30, 'jpg: red bar')
