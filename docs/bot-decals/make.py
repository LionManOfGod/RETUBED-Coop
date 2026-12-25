# Draws the bot squads' shirt pictures (768 x 684, as for player clothes) and an overview.
import math, random, os
from PIL import Image, ImageDraw, ImageFont
S=3; W,H=768,684
here=os.path.dirname(os.path.abspath(__file__))
def F(n,s): return ImageFont.truetype('C:/Windows/Fonts/'+n,int(s*S))
class P:
    def __init__(s,bg): s.i=Image.new('RGB',(W*S,H*S),bg); s.d=ImageDraw.Draw(s.i)
    def k(s,p): return [(x*S,y*S) for x,y in p]
    def poly(s,p,c): s.d.polygon(s.k(p),fill=c)
    def line(s,p,c,w):
        s.d.line(s.k(p),fill=c,width=int(w*S),joint='curve')
        for x,y in p: s.dot(x,y,w/2,c)
    def dot(s,x,y,r,c,ry=None): ry=ry or r; s.d.ellipse([(x-r)*S,(y-ry)*S,(x+r)*S,(y+ry)*S],fill=c)
    def text(s,x,y,t,f,c,**k): s.d.text((x*S,y*S),t,font=f,fill=c,anchor='mm',**k)
    def save(s,n): im=s.i.resize((W,H),Image.LANCZOS); im.save(os.path.join(here,n+'.png')); return im
def timmy(n):
    p=P('#f5c21b'); K='#2a2018'; r=random.Random(n)
    cx,cy=384,270
    p.dot(cx,cy,172,K); p.dot(cx,cy,158,'#ffe27a')
    for x,s in ((cx-62,1),(cx+62,-1)):
        p.dot(x,cy-28,46,K); p.dot(x,cy-28,38,'white'); p.dot(x+r.randint(-14,14),cy-28+r.randint(-12,12),11,K)
        p.line([(x-34*s,cy-88),(x+30*s,cy-108)],K,12)
    p.line([(cx-88+i*16,cy+76+(12 if i%2 else -12)) for i in range(12)],K,11)
    for x,y in ((cx+146,cy-116),(cx+182,cy-58)):
        p.dot(x,y+10,16,'#4aa8e0'); p.poly([(x-14,y+4),(x+14,y+4),(x,y-28)],'#4aa8e0')
    p.text(cx,528,'TIMMY',F('impact.ttf',120),K); p.text(cx,630,'#%d'%n,F('impact.ttf',76),K)
    return p.save('timmy-%d'%n)
def warden():
    p=P('#15181c'); C='#d9dee3'; cx=384
    sh=[(cx-170,90),(cx,50),(cx+170,90),(cx+160,300),(cx+100,410),(cx,480),(cx-100,410),(cx-160,300)]
    p.poly(sh,C); p.poly([(cx+(x-cx)*.9,262+(y-262)*.9) for x,y in sh],'#15181c')
    eye=[(cx+130*math.cos(a),235-(74*math.sin(a) if math.sin(a)>0 else 74*math.sin(a))) for a in [i*math.pi/40 for i in range(80)]]
    eye=[(cx+t*130,235-(1-t*t)*78) for t in [i/20-1 for i in range(41)]]+[(cx-t*130,235+(1-t*t)*78) for t in [i/20-1 for i in range(41)]]
    p.poly(eye,C); p.dot(cx,235,52,'#15181c'); p.dot(cx,222,20,C); p.poly([(cx-10,226),(cx+10,226),(cx+20,272),(cx-20,272)],C)
    p.text(cx,575,'WARDENS',F('bahnschrift.ttf',96),C); return p.save('wardens')
def breaker():
    p=P('#a51d1d'); K='#160c0c'; Y='#f2e9dc'; cx=384
    for i in range(-2,14): p.poly([(i*70,0),(i*70+35,0),(i*70-15,50),(i*70-50,50)],K); p.poly([(i*70,634),(i*70+35,634),(i*70-15,684),(i*70-50,684)],K)
    p.poly([(cx-130,90),(cx+130,90),(cx+130,480),(cx-130,480)],Y)
    p.poly([(cx-112,108),(cx+112,108),(cx+112,480),(cx-112,480)],K)
    hub=(cx,285); r=random.Random(4); pts=[]
    for i in range(24):
        a=i*math.pi/12; R=(175 if i%2==0 else 78)*(.85+.3*r.random()); pts.append((hub[0]+R*math.cos(a),hub[1]+R*math.sin(a)))
    p.poly(pts,Y); p.poly([(hub[0]+(x-hub[0])*.72,hub[1]+(y-hub[1])*.72) for x,y in pts],'#a51d1d')
    p.poly([(cx-22,225),(cx+22,225),(cx+13,305),(cx-13,305)],Y); p.dot(cx,335,16,Y)
    p.text(cx,560,'BREAKERS',F('STENCIL.TTF',104),Y); return p.save('breakers')
def magpie():
    p=P('#1f5a46'); K='#0d1512'; B='#f3f1e7'; G='#f0c23c'
    p.poly([(330,330),(120,470),(96,440),(290,270)],K); p.poly([(120,470),(96,440),(150,412),(160,440)],'#2e7fb5')
    p.dot(400,280,130,K,ry=96); p.dot(432,316,84,B,ry=58); p.dot(510,180,66,K)
    p.poly([(462,222),(548,232),(500,300),(420,300)],K)
    p.poly([(568,160),(660,190),(566,206)],'#33302a'); p.dot(528,166,13,B); p.dot(531,166,7,K)
    p.poly([(300,240),(430,230),(330,350),(250,340)],'#2e7fb5')
    for x in (400,448): p.line([(x,370),(x+6,436)],'#33302a',9); p.line([(x-18,440),(x+34,440)],'#33302a',8)
    p.dot(646,238,40,G); p.dot(646,238,27,'#1f5a46'); p.poly([(646,170),(666,190),(646,210),(626,190)],'#c9f2ff')
    p.text(384,560,'MAGPIES',F('impact.ttf',118),B); return p.save('magpies')
pics=[timmy(1),timmy(2),timmy(3),timmy(4),warden(),breaker(),magpie()]
sheet=Image.new('RGB',(1640,1180),'#5b6066'); d=ImageDraw.Draw(sheet); f=ImageFont.truetype('C:/Windows/Fonts/segoeuib.ttf',30)
def shirt(im,x,y,w,label):
    h=int(w*H/W); im=im.resize((w,h),Image.LANCZOS); m=Image.new('L',(w*4,h*4),0); q=ImageDraw.Draw(m)
    q.polygon([(int(a*w*4),int(b*h*4)) for a,b in ((.0,.07),(.3,0),(.38,.05),(.62,.05),(.7,0),(1,.07),(.96,1),(.04,1))],fill=255)
    sheet.paste(im,(x,y),m.resize((w,h),Image.LANCZOS)); d.text((x+w//2,y+h+26),label,font=f,fill='white',anchor='mm')
for i in range(4): shirt(pics[i],30+i*402,40,370,'Timmies, number %d'%(i+1))
for i,l in enumerate(('Wardens','Breakers','Magpies')): shirt(pics[4+i],50+i*530,560,480,l)
sheet.crop((0,0,1640,1060)).save(os.path.join(here,'overview.png'))
