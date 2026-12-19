import cv2, numpy as np

def px(path, pts):
    img = cv2.imread(path)
    print(path)
    for x,y,label in pts:
        b,g,r = img[y,x]
        print(f'  ({x},{y}) {label}: #{r:02x}{g:02x}{b:02x}')

# ex1: sample inside the circles at x=103..149 and the green/amber tile columns
px('examples/main example1.jpg', [
    (126,72,'circle1 center'),(110,72,'circle1 left edge'),(126,52,'circle1 top'),
    (340,80,'tile col1'),(346,150,'tile col1b'),(470,80,'tile col2'),(470,150,'tile col2b'),
    (340,290,'col1 low'),(470,430,'col2 bottom'),(50,260,'left bg')])
# ex2: dark navy gradient + green
px('examples/main example 2.jpg', [
    (10,10,'bg topleft'),(240,10,'bg topmid'),(470,10,'bg topright'),
    (100,80,'green area'),(40,200,'panel'),(240,200,'panel mid'),(240,600,'bottom'),
    (330,400,'small panel'),(280,50,'upper panel')])
# ex3: white theme + greens
px('examples/main example 3.jpg', [
    (135,228,'teal mark'),(320,6,'green mark top'),(170,45,'green mark'),(245,10,'top center'),
    (267,366,'green bottom'),(250,200,'center bg'),(60,200,'left bg')])
# images.png ramp
px('examples/images.png', [
    (143,138,'red block'),(230,130,'orange block'),(318,120,'yellow block'),
    (405,110,'lime block'),(495,100,'green block'),(585,90,'green2 block'),
    (144,400,'red thin bar'),(143,456,'red underline'),(300,250,'bg')])
# images.jpg bars column
px('examples/images.jpg', [
    (410,146,'yellow bar'),(410,216,'green bar'),(410,286,'green bar2'),
    (410,428,'red bar'),(380,280,'left of bars'),(200,280,'far left'),(430,270,'dark mark')])
# battery.png
px('examples/battery.png', [
    (235,50,'blue block'),(235,10,'blue top'),(120,150,'purple'),(300,200,'bg2'),
    (50,50,'bg topleft'),(550,200,'bg right')])
# microsoft webp
px('examples/microsoft-confirms-a-wider-roll-out-of-windows-11s-new-v0-M5T3NVDl7XDSHDXMNgjFiJ0iKwsGX2ODu7cybZeH3kw.webp', [
    (1140,455,'big green bar'),(1480,460,'green bar2'),(1580,460,'green bar3'),
    (690,455,'yellow bar'),(300,455,'red bar'),(960,540,'below bars'),(100,100,'topleft bg')])
