import cv2, numpy as np, os

def analyze(path):
    img = cv2.imread(path)
    h, w = img.shape[:2]
    gray = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)
    # saturation map to find colored regions
    hsv = cv2.cvtColor(img, cv2.COLOR_BGR2HSV)
    sat = hsv[:,:,1]
    # binarize high saturation
    mask = (sat > 60).astype(np.uint8)*255
    cnts, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    cnts = sorted(cnts, key=cv2.contourArea, reverse=True)[:8]
    print(f'--- {path} ({w}x{h}) saturated regions:')
    for c in cnts:
        x,y,bw,bh = cv2.boundingRect(c)
        area = cv2.contourArea(c)
        if area < 40: continue
        m = mask.copy(); cm = np.zeros_like(mask); cv2.drawContours(cm,[c],-1,255,-1)
        mean = cv2.mean(img, mask=cm.astype(np.uint8))[:3]
        b,g,r = mean
        fill = area/(bw*bh) if bw*bh else 0
        print(f'  bbox=({x},{y},{bw}x{bh}) area={area:.0f} fill={fill:.2f} color=#{int(r):02x}{int(g):02x}{int(b):02x}')

for f in sorted(os.listdir('examples')):
    p = os.path.join('examples',f)
    try: analyze(p)
    except Exception as e: print(f,'ERR',e)
