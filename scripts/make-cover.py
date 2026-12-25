from pathlib import Path
import argparse
from PIL import Image, ImageChops, ImageDraw, ImageFont, ImageOps

root = Path(__file__).resolve().parents[1]
p = argparse.ArgumentParser()
p.add_argument('--screenshot', type=Path, help='Use only a screenshot with synthetic demo data')
args = p.parse_args()
W,H = 1800,1200
out = root/'docs'
im = Image.new('RGB',(W,H))
im.putdata([tuple(int(v) for v in (13+15*g,17+29*g,26+37*g)) for g in
    (max(0,1-((x-1400)/1050)**2-((y-470)/920)**2) for y in range(H) for x in range(W))])
d = ImageDraw.Draw(im)
fg, muted, teal, amber = '#F3F7FD', '#B4C4D8', '#61E6CE', '#FFAF76'
def font(size,bold=False):
    return ImageFont.truetype('segoeuib.ttf' if bold else 'segoeui.ttf',size)
def text(x,y,s,size,col=fg,bold=False):
    d.text((x,y),s,font=font(size,bold),fill=col,anchor='lt')
def box(x,y,w,h,fill,outline=None,r=20):
    d.rounded_rectangle((x,y,x+w,y+h),radius=r,fill=fill,outline=outline,width=2)
for i in range(940,1790,54):
    d.line((i,240,i,1090),fill='#202D3E',width=1)
for j in range(240,1090,54):
    d.line((940,j,1785,j),fill='#202D3E',width=1)
box(104,102,64,64,teal,r=17)
d.line((120,124,145,124,153,132,153,148,120,148,120,124),fill='#10282F',width=4,joint='curve')
text(187,121,'ПОРТФОЛИО  /  WINDOWS',26,muted,True)
text(96,335,'WinFileOrganizer',143,fg,True)
d.rounded_rectangle((105,520,187,528),radius=4,fill=amber)
text(105,573,'Сортировка файлов',53,fg,True)
text(105,648,'и поиск по документам',53,fg,True)
for x,w,label,col in [(104,202,'Windows .EXE',teal),(326,176,'C# · WPF',amber)]:
    box(x,786,w,62,'#1A293A','#35465A',16)
    text(x+21,804,label,27,col,True)
d.line((104,1030,1696,1030),fill='#35465A',width=2)
text(104,1063,'ДЕСКТОПНАЯ УТИЛИТА',25,muted,True)
text(1443,1063,'WINFILEORGANIZER  /  01',25,teal,True)
if args.screenshot:
    screenshot=Image.open(args.screenshot).convert('RGB')
    screenshot.thumbnail((735,540),Image.Resampling.LANCZOS)
    x,y=1324-screenshot.width//2,588-screenshot.height//2
    box(x-12,y-12,screenshot.width+24,screenshot.height+24,'#24364A','#53697F',19)
    mask=Image.new('L',screenshot.size)
    ImageDraw.Draw(mask).rounded_rectangle((0,0,screenshot.width-1,screenshot.height-1),radius=10,fill=255)
    im.paste(screenshot,(x,y),mask)
    text(970,908,'ОКНО ПРИЛОЖЕНИЯ  /  ДЕМОДАННЫЕ',25,teal,True)
else:
    box(970,285,728,606,'#162331','#35495D',30)
    for x,y,w,h in [(1080,415,230,285),(1150,480,230,285)]:
        box(x,y,w,h,'#233B4A','#559D9A',26)
        d.rounded_rectangle((x+38,y+50,x+w-38,y+60),radius=5,fill=teal)
        for q in range(3):
            d.rounded_rectangle((x+38,y+102+35*q,x+w-50-19*q,y+110+35*q),radius=4,fill='#577888')
    d.ellipse((1370,475,1558,663),outline=amber,width=23,fill='#1D2D3B')
    d.line((1515,620,1592,705),fill=amber,width=26)
    d.ellipse((1579,692,1605,718),fill=amber)
    text(1030,820,'ФАЙЛЫ  /  ПРАВИЛА  /  ПОИСК',28,teal,True)
im.save(out/'winfile-organizer-cover.png',optimize=True)
im.resize((660,440),Image.Resampling.LANCZOS).save(out/'winfile-organizer-cover-660.jpg',quality=94,optimize=True)
