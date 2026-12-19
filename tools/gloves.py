"""blender -b --python tools/gloves.py -- source.glb output.glb"""
import bpy, math, sys, os
from mathutils import Vector
src,dst=sys.argv[sys.argv.index('--')+1:]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=os.path.abspath(src))
def material(name,rgb,rough=.7):
 m=bpy.data.materials.new(name)
 m.diffuse_color=(*rgb,1);m.roughness=rough
 return m
fabric=material("Yanki Woven",(.024,.030,.047))
cuff=material("Yanki Rib",(.045,.052,.066))
trim=material("Reflective Stitch",(.16,.17,.20),.52)
accent=material("Amber Tab",(.97,.24,.008),.44)
def mesh(name,verts,faces,mat,parent):
 me=bpy.data.meshes.new(name);me.from_pydata(verts,[],faces);me.update()
 o=bpy.data.objects.new(name,me);bpy.context.collection.objects.link(o)
 o.parent=parent;me.materials.append(mat)
 for f in me.polygons:f.use_smooth=True
 return o
def sleeve(hand,axis,base,profile,mat,fold=0,count=32):
 u=axis.cross(Vector((0,0,1))).normalized()
 v=axis.cross(u)
 verts=[];faces=[]
 for k,(x,r) in enumerate(profile):
  for i in range(count):
   t=math.tau*i/count
   rr=r*(1+fold*(.55*math.sin(5*t+x*11)+.32*math.cos(9*t+x*50)+.12*math.sin(12*t)))
   verts.append(base+x*axis+rr*(math.cos(t)*u+math.sin(t)*v))
   if k:
    a=k*count+i;b=k*count+(i+1)%count
    faces.append((a-count,b-count,b,a))
 mesh('Cuff',verts,faces,mat,hand)
for side in ['Left','Right']:
 hand=bpy.data.objects['FPS_Hand_'+side]
 if side=='Left':
  base=Vector((.085,.05,-.04));axis=Vector((-.20,.045,-.067)).normalized()
 else:
  base=Vector((-.145,-.049,-.102));axis=Vector((-.20,-.03,-.067)).normalized()
 sleeve(hand,axis,base,[(0,.036),(.01,.043),(.041,.046),(.055,.049),(.064,.048),(.083,.055),(.096,.051),(.121,.058),(.138,.054),(.177,.063),(.216,.062),(.27,.069),(.36,.074)],fabric,.062)
 sleeve(hand,axis,base,[(.001,.039),(.005,.045),(.009,.046),(.04,.048),(.045,.046)],cuff,.025)
 for i in range(7):
  x=.009+.0046*i;r=.0465+i*.00029
  sleeve(hand,axis,base,[(x,r-.001),(x+.001,r+.0009),(x+.002,r-.001)],trim if i==0 else fabric)
 sleeve(hand,axis,base,[(.048,.047),(.05,.05),(.055,.051),(.058,.048)],cuff)
 # Convex segmented knuckle pads and a raised thumb following the fore-end.
 for i in range(4):
  bpy.ops.mesh.primitive_uv_sphere_add(segments=12,ring_count=8)
  pad=bpy.context.object;pad.parent=hand;pad.data.materials.append(cuff)
  pad.scale=(.017,.010,.008)
  pad.location=(.16,.023+i*.018,-.011) if side=='Left' else (-.067,-.02-i*.017,-.071)
  for f in pad.data.polygons:f.use_smooth=True
 if side=='Left':
  for j in range(3):
   bpy.ops.mesh.primitive_uv_sphere_add(segments=16,ring_count=10)
   o=bpy.context.object;o.parent=hand;o.location=(.107+.024*j,.039-.004*j,-.018+.013*j)
   o.scale=(.028-.003*j,.016-.001*j,.016-.001*j);o.rotation_euler.y=-.52+.12*j
   o.data.materials.append(fabric if j!=1 else cuff)
   for f in o.data.polygons:f.use_smooth=True
 # Merge added parts per hand to preserve the existing two animation pivots.
 bpy.context.view_layer.update()
 bpy.ops.object.select_all(action='DESELECT')
 for obj in list(hand.children):
  mw=obj.matrix_world.copy();obj.parent=None;obj.matrix_world=mw;obj.select_set(True)
 hand.select_set(True);bpy.context.view_layer.objects.active=hand
 bpy.ops.object.join()
bpy.ops.export_scene.gltf(filepath=os.path.abspath(dst),export_format='GLB',export_yup=True,export_materials='EXPORT')
