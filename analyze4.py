import cv2, numpy as np
from collections import Counter

def region_info(path, x,y,w,h, label=''):
    img = cv2.imread(path)
    crop = img[y:y+h, x:x+w]
    cnt = Counter(map(tuple, crop.reshape(-1,3)))
    top = [(f'#{b:02x}{g:02x}{r:02x}', c) for (r,g,b),c in cnt.most_common(6)]
    print(f'{label} ({x},{y} {w}x{h}):', top)

# main example.jpg: taskbar bottom region + top-left blue region
region_info('examples/main example.jpg', 0,587,1154,62, 'bottom taskbar')
region_info('examples/main example.jpg', 0,0,346,67, 'topleft blue')
region_info('examples/main example.jpg', 830,587,324,62, 'bottomright blue')
region_info('examples/main example.jpg', 556,567,65,37, 'green bit')
region_info('examples/main example.jpg', 400,250,300,150, 'center')
print()
# main example1.jpg: right side panels
region_info('examples/main example1.jpg', 320,40,240,470, 'right column')
region_info('examples/main example1.jpg', 0,0,320,519, 'left half')
print()
# main example 2.jpg dark theme
region_info('examples/main example 2.jpg', 0,0,479,640, 'full')
region_info('examples/main example 2.jpg', 0,0,479,120, 'top')
region_info('examples/main example 2.jpg', 0,520,479,120, 'bottom')
print()
# main example 3.jpg
region_info('examples/main example 3.jpg', 0,0,494,404, 'full')
region_info('examples/main example 3.jpg', 100,190,150,80, 'teal region')
