"""Bake the star panorama and a low-resolution flow field for illuminated dust."""
from pathlib import Path
import numpy as np
from PIL import Image

W, H = 4096, 2048
rng = np.random.default_rng(713)
lattice = rng.random((64, 64, 64), dtype=np.float32)
PI = np.pi

def unit(x):
    return np.asarray(x) / np.linalg.norm(x)

def noise(x, y, z):
    ix, iy, iz = (np.floor(a).astype(np.int32) for a in (x, y, z))
    fx, fy, fz = (a - i for a, i in zip((x,y,z),(ix,iy,iz)))
    fx, fy, fz = (f*f*(3-2*f) for f in (fx,fy,fz))
    def layer(k):
        def line(j):
            a = lattice[ix%64,(iy+j)%64,(iz+k)%64]
            b = lattice[(ix+1)%64,(iy+j)%64,(iz+k)%64]
            return a + (b-a)*fx
        a, b = line(0), line(1)
        return a + (b-a)*fy
    a, b = layer(0), layer(1)
    return a + (b-a)*fz

def fbm(x, y, z, octaves=4):
    v = 0
    for k in range(octaves):
        v += (noise(x,y,z)-.5) * .54**k
        x,y,z = y*2.08+10, z*2.08-7, x*2.08+3
    return v

def rgb(k, color):
    return np.asarray(k)[...,None]*np.array(color)

def planet(pic,x,y,z,axis,radius,moon=False):
    dx,dy,dz = axis
    proj = x*dx+y*dy+z*dz
    sin2 = np.maximum(0,1-proj*proj)
    ang = np.sqrt(sin2)/radius
    above = (proj>0) & (ang>=1) & (ang<1.18)
    # A grazing atmospheric path catches light chiefly on the sunlit limb.
    light = unit((.83,.48,-.32))
    edgeLight=np.clip(((x-dx*proj)*light[0]+(y-dy*proj)*light[1]+(z-dz*proj)*light[2])/radius,0,1)
    pic[above] += rgb(np.exp(-45*(ang[above]-1))*edgeLight[above]**1.2, (22,47,56) if moon else (86,112,118))
    hit = (proj>0) & (ang<1)
    if not np.any(hit): return
    dist=proj[hit]-np.sqrt(np.maximum(0,radius**2-sin2[hit]))
    n=np.stack([(v[hit]*dist-d)/radius for v,d in zip((x,y,z),axis)],axis=-1)
    nx,ny,nz=n.T
    lighting=n@light
    if moon:
        grain=fbm(nx*18,ny*18,nz*18,5)
        rock=fbm(nx*5,ny*5,nz*5)
        surface=rgb(1+rock*.45+grain*.36,(148,169,177))
        for center,r in craters:
            chord=np.sum((n-center)**2,axis=1)**.5/r
            surface *= (1-.30*np.exp(-((chord-.84)/.26)**2)+.20*np.exp(-((chord-1.08)/.13)**2))[:,None]
    else:
        lat=ny*.936+nx*.346
        lon=np.arctan2(nz,nx)
        coarse=fbm(nx*7+10,ny*9,nz*7)
        # Differential flow and compact anticyclones bend the cloud belts.
        flow=lat+.033*coarse+.013*np.sin(lon*6+lat*17)
        for px,py,sx,sy in [(-1.05,.16,.28,.064),(-1.72,-.31,.18,.044),(-1.46,.48,.15,.040),(-.64,-.49,.24,.055)]:
            u=np.arctan2(np.sin(lon-px),np.cos(lon-px))/sx
            v=(flow-py)/sy
            rot=3.25*np.exp(-(u*u+v*v)*.82)
            flow=flow+sy*(u*np.sin(rot)+v*(np.cos(rot)-1))
        turbulence=fbm(nx*28+flow*16,ny*14,nz*23,5)
        band=.5+.5*np.sin(flow*29+1.4*np.sin(flow*17)+.73*coarse+1.3*turbulence)
        detail=.5+.5*np.sin(flow*154+2*np.sin(flow*39)+3.1*turbulence)
        surface=rgb(1-band,(112,83,117))+rgb(band,(229,189,169))
        surface+=rgb(detail-.44,(33,34,29))+rgb(turbulence,(26,31,35))
        fine=.5+.5*np.sin(flow*280+4.3*turbulence)
        surface+=rgb(fine-.5,(9,11,14))
        pearl=.5+.5*np.sin(flow*17+coarse*2.3+nx*.8)
        surface+=rgb(pearl*detail,(1,12,20))
    day=np.maximum(lighting,0)**.53
    night=np.exp(-12*np.maximum(-lighting,0))
    limb=np.sqrt(np.maximum(0,1-ang[hit]**2))
    pic[hit]=rgb(1,(6,13,27))+surface*day[:,None]+rgb(night,(8,12,18))
    pic[hit]+=rgb((1-limb)**4*np.clip(lighting*1.8+.09,0,1),(107,148,162) if not moon else (26,42,50))

craters=[(unit(rng.normal(size=3)),rng.uniform(.035,.17)) for _ in range(74)]
planet_dir=unit((-.81,.10,1))
moon_dir=unit((.74,.32,1))
lon=((np.arange(W)+.5)/W-.5)*2*PI
image=np.zeros((H,W,3),np.float32)
dust=np.zeros((H//2,W//2,3),np.uint8)
blocked=np.zeros((H,W),bool)
for row in range(0,H,64):
    lat=(.5-(np.arange(row,row+64)+.5)/H)*PI
    x=np.cos(lat[:,None])*np.sin(lon)
    y=np.broadcast_to(np.sin(lat)[:,None],x.shape)
    z=np.cos(lat[:,None])*np.cos(lon)
    base=fbm(x*5,y*5,z*5)
    fine=fbm(x*21+base,y*21+2,z*21-3)
    mid=(x*.37+y*.88-z*.37)+base*.14
    wide=np.exp(-(mid/.26)**2)
    wisps=wide*np.maximum(.04,.51+base*.94+fine*.49)
    vein=np.exp(-((mid+.021+.08*fine)/.041)**2)
    cool=np.clip(.54+.49*x-.25*z+base*.63,0,1)
    pic=rgb(1,(9,10,27))+rgb((base+.8)*.55,(9,7,17))
    pic+=rgb(wisps*(1-cool),(72,33,76))+rgb(wisps*cool,(24,76,93))
    pic+=rgb(wisps*np.maximum(0,base+fine*.68-.13)*3.7,(49,57,58))
    pic*=1-.42*vein[...,None]
    for axis,r,moon in [(planet_dir,.313,False),(moon_dir,.047,True)]:
        planet(pic,x,y,z,axis,r,moon)
        dot=x*axis[0]+y*axis[1]+z*axis[2]
        blocked[row:row+64]|=dot>np.sqrt(1-r*r)
    # Bake the folds into spherical coordinates so they wrap in every direction.
    # Red measures distance across the dust sheet; blue varies the pigment along it.
    cross=mid+.085*np.sin(4.8*x+2.1*z+1.6*base)+.048*fine
    density=np.exp(-(cross/.32)**4)*np.clip(.77+.57*base+.27*fine,.18,1)
    # Keep the folded notes silhouetted in a quieter patch of sky.
    density*=1-.87*np.clip((z-.925)/.068,0,1)
    density[blocked[row:row+64]]=0
    field=np.stack((.5+cross/.91,density,.5+.33*base+.15*fine),axis=-1)
    field=field.reshape(32,2,W//2,2,3).mean(axis=(1,3))
    dust[row//2:(row+64)//2]=np.rint(255*np.clip(field,0,1)).astype(np.uint8)
    image[row:row+64]=pic
# Uniform solid angle, a range of star magnitudes, and a few lens-scale glints.
for _ in range(26000):
    lon=rng.uniform(-PI,PI); lat=np.arcsin(rng.uniform(-1,1))
    cy=int((.5-lat/PI)*H);cx=int((lon/(2*PI)+.5)*W)%W
    if blocked[cy,cx]:continue
    power=rng.random()**3
    bright=26+200*power
    rad=.44+.58*power
    warm=rng.random()
    tint=np.array((1,.83,.65) if warm<.19 else (.73,.85,1) if warm>.54 else (.94,.97,1))
    for yy in range(-3,4):
        if cy+yy<0 or cy+yy>=H:continue
        for xx in range(-3,4):
            dot=np.exp(-.9*(xx*xx+yy*yy)/(rad*rad))
            image[cy+yy,(cx+xx)%W]+=bright*dot*tint
    if power>.987:
        for k in range(2,8):
            for ax,ay in [(k,0),(-k,0),(0,k),(0,-k)]:
                if 0<=cy+ay<H:image[cy+ay,(cx+ax)%W]+=tint*49*(1-k/8)**2
image+=rng.uniform(-.48,.48,image.shape).astype(np.float32)
path=Path(__file__).resolve().parents[1]/'Assets/Resources/FlightCelestialSky.jpg'
Image.fromarray(np.uint8(np.clip(image,0,255))).save(path,quality=96,subsampling=0)

Image.fromarray(dust).save(path.with_name("FlightCosmicDust.png"))
