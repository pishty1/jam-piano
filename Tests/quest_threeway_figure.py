"""Make the user-facing comparison from the two saved held-out result tables."""
import csv
from PIL import Image, ImageDraw
import numpy as np
from quest_camera_benchmark import font
from quest_threeway_features import OUT, raw

COLORS={'background':'#101a20','panel':'#1b2932','text':'#edf4f6','muted':'#b4c5cc','line':'#3b505c',
        'physical':'#ffffff','ink':'#ffaf52','camera':'#52eed9'}
def read(file):
    with (OUT/file).open() as stream:return list(csv.DictReader(stream))
def make():
    first=read('held-out-errors.csv')
    second=read('camera-registered-errors.csv')
    methods=['Current','Canny','TEED']
    fig=Image.new('RGB',(1240,881),COLORS['background'])
    d=ImageDraw.Draw(fig)
    def text(x,y,s,size=19,color='text',bold=False):
        d.text((x,y),s,font=font(size,bold),fill=COLORS[color])
    text(34,25,'Which method keeps both ends aligned?',37,bold=True)
    text(36,78,'Six Quest views  /  Three held-out bass–treble pairs  /  66 scored boundaries',21,'muted')
    for x,title,source in [(32,'Starting from the saved overlay',first),(636,'Using physical landmarks for placement',second)]:
        d.rounded_rectangle((x,132,x+574,371),radius=14,fill=COLORS['panel'])
        text(x+20,149,title,23,bold=True)
        text(x+20,187,'90th-percentile boundary error, in camera pixels',17,'muted')
        for j,name in enumerate(['Method','Bass','Treble','Within 2 px']):
            text(x+[20,210,307,404][j],226,name,17,'muted')
        d.line((x+20,252,x+550,252),fill=COLORS['line'])
        for i,m in enumerate(methods):
            rows=[r for r in source if r['method']==m]
            nums=[np.percentile([float(r['error_px']) for r in rows if r['region']==s],90) for s in ['bass','treble']]
            count=sum(float(r['error_px'])<=2 for r in rows)
            for j,s in enumerate([m,*[f'{v:.1f}' for v in nums],f'{count} / {len(rows)}']):
                text(x+[20,210,307,404][j],262+i*34,s,21)
    text(33,402,'Where the predictions landed on two held-out views',23,bold=True)
    text(35,440,'White ring = physical edge     Orange + = saved placement replay     Teal × = landmark placement replay',19,'muted')
    xs=[34,335,636,937]
    for x,m in zip(xs,['Raw camera',*methods]):text(x,485,m,19,bold=True)
    shots=[('163534495','rear',7,'Bass   /   white key at the casing   /   16:35:34'),('173156609','seam',50,'Treble   /   white-key gap near the high end   /   17:31:56')]
    for i,(t,k,s,caption) in enumerate(shots):
        y=522+166*i
        def row(src,m):return next(r for r in src if r['capture']==t and r['feature']==k and int(r['slot'])==s and r['method']==m)
        ref=row(first,'Current')
        cx,cy=map(float,(ref['reference_x'],ref['reference_y']))
        scale=2
        left,top=int(round(cx))-67,int(round(cy))-33
        photo=Image.fromarray(raw(t)[:,:,::-1]).crop((left,top,left+135,top+64)).resize((270,128),Image.Resampling.BICUBIC)
        def pos(x,y):return (round((float(x)-left+.5)*scale-.5),round((float(y)-top+.5)*scale-.5))
        for x,m in zip(xs,['Raw camera',*methods]):
            tile=photo.copy()
            painter=ImageDraw.Draw(tile)
            a,b=pos(cx,cy);painter.ellipse((a-7,b-7,a+7,b+7),outline='white',width=2)
            if m!='Raw camera':
                for src,mode in [(first,'ink'),(second,'camera')]:
                    r=row(src,m);a,b=pos(r['prediction_x'],r['prediction_y'])
                    col=COLORS[mode]
                    if mode=='ink':
                        painter.line((a-6,b,a+6,b),fill=col,width=3);painter.line((a,b-6,a,b+6),fill=col,width=3)
                    else:
                        painter.line((a-4,b-4,a+4,b+4),fill=col,width=2);painter.line((a+4,b-4,a-4,b+4),fill=col,width=2)
            fig.paste(tile,(x,y))
        text(35,y+132,caption,17,'muted')
    fig.save(OUT/'comparison.png')
if __name__=='__main__': make()
