bl_info = {
    "name": "Flat Texturer",
    "author": "Dont Say Hello",
    "version": (1, 0, 0),
    "blender": (4, 2, 0),
    "location": "3D View > Sidebar (N) > Flat Tex",
    "description": "Pick a PNG from a folder and slap it onto selected faces with a simple projection. PS1-style flat texturing.",
    "category": "UV",
}

import os
import math
import bpy
import bmesh
import bpy.utils.previews
from mathutils import Vector, Matrix
from bpy.props import (StringProperty, EnumProperty, FloatProperty, BoolProperty, PointerProperty)

IMG_EXT = (".png", ".jpg", ".jpeg", ".tga", ".bmp")
_previews = None
_items_cache = []          # must stay referenced while Blender shows the enum
_items_dir = None


# ------------------------------------------------------------------ library

def library_dir(context):
    return bpy.path.abspath(context.scene.flat_tex.library)


def scan_library(context, force=False):
    global _items_cache, _items_dir
    d = library_dir(context)
    if not force and d == _items_dir and _items_cache:
        return _items_cache
    _items_dir = d
    _previews.clear()
    items = []
    if os.path.isdir(d):
        files = sorted(f for f in os.listdir(d) if f.lower().endswith(IMG_EXT))
        for i, f in enumerate(files):
            p = os.path.join(d, f)
            thumb = _previews.load(p, p, 'IMAGE')
            items.append((p, os.path.splitext(f)[0], p, thumb.icon_id, i))
    if not items:
        items = [("NONE", "(no images in folder)", "", 0, 0)]
    _items_cache = items
    return items


def texture_items(self, context):
    return scan_library(context)


def get_image(path, pixelated):
    img = bpy.data.images.load(path, check_existing=True)
    return img


def get_material(img, pixelated):
    name = "FT_" + os.path.splitext(img.name)[0]
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name)
        if hasattr(mat, "use_nodes") and not mat.use_nodes:
            mat.use_nodes = True
        nt = mat.node_tree
        bsdf = next((n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED'), None)
        if bsdf is None:
            bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
            out = next((n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL'), None) or nt.nodes.new("ShaderNodeOutputMaterial")
            nt.links.new(bsdf.outputs[0], out.inputs[0])
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.name = "FT_Image"
        tex.location = (bsdf.location.x - 320, bsdf.location.y)
        nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        if "Roughness" in bsdf.inputs:
            bsdf.inputs["Roughness"].default_value = 1.0
        if img.alpha_mode != 'NONE' and img.depth in (32, 64, 128):
            nt.links.new(tex.outputs["Alpha"], bsdf.inputs["Alpha"])
            if hasattr(mat, "surface_render_method"):
                mat.surface_render_method = 'DITHERED'
    tex = mat.node_tree.nodes.get("FT_Image")
    if tex:
        tex.image = img
        tex.interpolation = 'Closest' if pixelated else 'Linear'
    mat.diffuse_color = (1, 1, 1, 1)
    return mat


def blank_material():
    mat = bpy.data.materials.get("FT_Untextured")
    if mat is None:
        mat = bpy.data.materials.new("FT_Untextured")
        mat.diffuse_color = (0.55, 0.55, 0.55, 1)
    return mat


def material_slot_index(obj, mat):
    if len(obj.data.materials) == 0:
        # faces default to slot 0: keep it for "untextured" so only the selection gets the texture
        obj.data.materials.append(blank_material())
    for i, m in enumerate(obj.data.materials):
        if m == mat:
            return i
    obj.data.materials.append(mat)
    return len(obj.data.materials) - 1


# ------------------------------------------------------------------ helpers

def edit_bm(context):
    obj = context.edit_object
    if obj is None or obj.type != 'MESH':
        return None, None, None
    bm = bmesh.from_edit_mesh(obj.data)
    uv = bm.loops.layers.uv.verify()
    return obj, bm, uv


def selected_faces(bm):
    return [f for f in bm.faces if f.select]


def axis_basis(mode, context, obj):
    """Returns (right, up) world vectors for the projection."""
    if mode == 'VIEW':
        rv3d = context.region_data
        if rv3d is None and context.space_data and context.space_data.type == 'VIEW_3D':
            rv3d = context.space_data.region_3d
        if rv3d is None:
            return None
        rot = rv3d.view_rotation
        return rot @ Vector((1, 0, 0)), rot @ Vector((0, 1, 0))
    table = {
        'TOP':    (Vector((1, 0, 0)), Vector((0, 1, 0))),
        'BOTTOM': (Vector((1, 0, 0)), Vector((0, -1, 0))),
        'FRONT':  (Vector((1, 0, 0)), Vector((0, 0, 1))),
        'BACK':   (Vector((-1, 0, 0)), Vector((0, 0, 1))),
        'RIGHT':  (Vector((0, 1, 0)), Vector((0, 0, 1))),
        'LEFT':   (Vector((0, -1, 0)), Vector((0, 0, 1))),
    }
    return table[mode]


def uv_bounds(faces, uv):
    us = [l[uv].uv.x for f in faces for l in f.loops]
    vs = [l[uv].uv.y for f in faces for l in f.loops]
    return min(us), min(vs), max(us), max(vs)


def project(context, obj, bm, uv, faces, s, img):
    if s.projection == 'FACE':
        for f in faces:
            n = len(f.loops)
            corners = [(0, 0), (1, 0), (1, 1), (0, 1)] if n == 4 else \
                      [(0.5 + 0.5 * math.cos(2 * math.pi * i / n - math.pi * 0.75) * math.sqrt(2),
                        0.5 + 0.5 * math.sin(2 * math.pi * i / n - math.pi * 0.75) * math.sqrt(2)) for i in range(n)]
            for l, c in zip(f.loops, corners):
                l[uv].uv = c
        return True
    basis = axis_basis(s.projection, context, obj)
    if basis is None:
        return False
    right, up = basis
    mw = obj.matrix_world
    for f in faces:
        for l in f.loops:
            p = mw @ l.vert.co
            l[uv].uv = (p.dot(right), p.dot(up))
    u0, v0, u1, v1 = uv_bounds(faces, uv)
    w, h = max(u1 - u0, 1e-8), max(v1 - v0, 1e-8)
    if s.fit == 'STRETCH':
        su, sv, ou, ov = 1 / w, 1 / h, 0, 0
    elif s.fit == 'ASPECT':
        ia = (img.size[0] / img.size[1]) if img and img.size[1] else 1.0
        k = min(ia / w, 1 / h)
        su, sv = k / ia, k
        ou, ov = (1 - w * su) / 2, (1 - h * sv) / 2
    else:  # WORLD: one texture repeat per tile_size world units
        su = sv = 1 / max(s.tile_size, 1e-6)
        ou, ov = 0, 0
        u0, v0 = 0, 0
    for f in faces:
        for l in f.loops:
            x, y = l[uv].uv
            l[uv].uv = ((x - u0) * su + ou, (y - v0) * sv + ov)
    return True


def transform_selected_uvs(context, fn):
    obj, bm, uv = edit_bm(context)
    if obj is None:
        return False
    faces = selected_faces(bm)
    if not faces:
        return False
    u0, v0, u1, v1 = uv_bounds(faces, uv)
    c = Vector(((u0 + u1) / 2, (v0 + v1) / 2))
    for f in faces:
        for l in f.loops:
            p = Vector(l[uv].uv) - c
            l[uv].uv = fn(p) + c
    bmesh.update_edit_mesh(obj.data)
    return True


# ------------------------------------------------------------------ operators

class FT_OT_apply(bpy.types.Operator):
    bl_idname = "flat_tex.apply"
    bl_label = "Apply To Selected Faces"
    bl_description = "Assign the chosen texture to the selected faces and project UVs"
    bl_options = {'REGISTER', 'UNDO'}

    @classmethod
    def poll(cls, context):
        return context.mode == 'EDIT_MESH'

    def execute(self, context):
        s = context.scene.flat_tex
        if s.texture in ("", "NONE"):
            self.report({'WARNING'}, "Pick a texture first (put PNGs in the library folder)")
            return {'CANCELLED'}
        obj, bm, uv = edit_bm(context)
        faces = selected_faces(bm)
        if not faces:
            self.report({'WARNING'}, "Select some faces first")
            return {'CANCELLED'}
        img = get_image(s.texture, s.pixelated)
        mat = get_material(img, s.pixelated)
        idx = material_slot_index(obj, mat)
        bm = bmesh.from_edit_mesh(obj.data)   # slot append can invalidate
        uv = bm.loops.layers.uv.verify()
        faces = selected_faces(bm)
        for f in faces:
            f.material_index = idx
        if s.projection != 'KEEP':
            if not project(context, obj, bm, uv, faces, s, img):
                self.report({'WARNING'}, "View projection needs to run from the 3D viewport")
        bmesh.update_edit_mesh(obj.data)
        return {'FINISHED'}


class FT_OT_uv_xform(bpy.types.Operator):
    bl_idname = "flat_tex.uv_xform"
    bl_label = "Adjust UVs"
    bl_description = "Rotate / flip / scale / move the UVs of the selected faces"
    bl_options = {'REGISTER', 'UNDO'}
    action: EnumProperty(items=[(a, a, "") for a in
                                ("ROT_CW", "ROT_CCW", "FLIP_U", "FLIP_V", "GROW", "SHRINK",
                                 "LEFT", "RIGHT", "UP", "DOWN")])

    @classmethod
    def poll(cls, context):
        return context.mode == 'EDIT_MESH'

    def execute(self, context):
        st = context.scene.flat_tex.nudge
        a = self.action
        fns = {
            "ROT_CW":  lambda p: Vector((p.y, -p.x)),
            "ROT_CCW": lambda p: Vector((-p.y, p.x)),
            "FLIP_U":  lambda p: Vector((-p.x, p.y)),
            "FLIP_V":  lambda p: Vector((p.x, -p.y)),
            "GROW":    lambda p: p * 1.1,
            "SHRINK":  lambda p: p / 1.1,
            "LEFT":    lambda p: p + Vector((-st, 0)),
            "RIGHT":   lambda p: p + Vector((st, 0)),
            "UP":      lambda p: p + Vector((0, st)),
            "DOWN":    lambda p: p + Vector((0, -st)),
        }
        if not transform_selected_uvs(context, fns[a]):
            self.report({'WARNING'}, "Select some faces first")
            return {'CANCELLED'}
        return {'FINISHED'}


class FT_OT_pick(bpy.types.Operator):
    bl_idname = "flat_tex.pick"
    bl_label = "Pick From Active Face"
    bl_description = "Select the texture used by the active face in the library"
    bl_options = {'REGISTER'}

    @classmethod
    def poll(cls, context):
        return context.mode == 'EDIT_MESH'

    def execute(self, context):
        obj, bm, uv = edit_bm(context)
        f = bm.faces.active or next(iter(selected_faces(bm)), None)
        if f is None or f.material_index >= len(obj.data.materials):
            return {'CANCELLED'}
        mat = obj.data.materials[f.material_index]
        tex = mat and mat.node_tree and mat.node_tree.nodes.get("FT_Image")
        if not tex or not tex.image:
            self.report({'WARNING'}, "That face has no Flat Texturer texture")
            return {'CANCELLED'}
        path = bpy.path.abspath(tex.image.filepath)
        keys = [i[0] for i in scan_library(context)]
        match = next((k for k in keys if os.path.normcase(os.path.abspath(k)) == os.path.normcase(os.path.abspath(path))), None)
        if match is None:
            self.report({'WARNING'}, "Texture is not in the current library folder")
            return {'CANCELLED'}
        context.scene.flat_tex.texture = match
        return {'FINISHED'}


class FT_OT_select_same(bpy.types.Operator):
    bl_idname = "flat_tex.select_same"
    bl_label = "Select Faces With This Texture"
    bl_options = {'REGISTER', 'UNDO'}

    @classmethod
    def poll(cls, context):
        return context.mode == 'EDIT_MESH'

    def execute(self, context):
        s = context.scene.flat_tex
        obj, bm, uv = edit_bm(context)
        idxs = set()
        for i, m in enumerate(obj.data.materials):
            t = m and m.node_tree and m.node_tree.nodes.get("FT_Image")
            if t and t.image and os.path.normcase(os.path.abspath(bpy.path.abspath(t.image.filepath))) == os.path.normcase(os.path.abspath(s.texture)):
                idxs.add(i)
        for f in bm.faces:
            f.select_set(False)
        for f in bm.faces:
            if f.material_index in idxs:
                f.select_set(True)
        bm.select_flush_mode()
        bmesh.update_edit_mesh(obj.data)
        return {'FINISHED'}


class FT_OT_refresh(bpy.types.Operator):
    bl_idname = "flat_tex.refresh"
    bl_label = "Reload Library"
    bl_description = "Rescan the folder (after adding or changing PNGs) and reload images"

    def execute(self, context):
        scan_library(context, force=True)
        for img in bpy.data.images:
            if img.source == 'FILE' and img.filepath:
                img.reload()
        return {'FINISHED'}


class FT_OT_open_folder(bpy.types.Operator):
    bl_idname = "flat_tex.open_folder"
    bl_label = "Open Folder"

    def execute(self, context):
        d = library_dir(context)
        os.makedirs(d, exist_ok=True)
        bpy.ops.wm.path_open(filepath=d)
        return {'FINISHED'}


class FT_OT_show(bpy.types.Operator):
    bl_idname = "flat_tex.show"
    bl_label = "Show Textures In Viewport"
    bl_description = "Solid shading with texture colour, so you see the PNGs while working"

    def execute(self, context):
        sh = context.space_data.shading if context.space_data and context.space_data.type == 'VIEW_3D' else None
        if sh:
            sh.type = 'SOLID'
            sh.color_type = 'TEXTURE'
            sh.light = 'FLAT' if context.scene.flat_tex.flat_light else 'STUDIO'
        return {'FINISHED'}


class FT_OT_mirror(bpy.types.Operator):
    bl_idname = "flat_tex.mirror"
    bl_label = "Copy Texturing To Target"
    bl_description = ("Copy materials and UVs from the active mesh to the target mesh. "
                      "Works when the target has the same topology, e.g. the mirrored other hand")
    bl_options = {'REGISTER', 'UNDO'}

    def execute(self, context):
        s = context.scene.flat_tex
        src = context.active_object
        dst = s.mirror_target
        if not src or src.type != 'MESH' or not dst or dst.type != 'MESH' or dst == src:
            self.report({'WARNING'}, "Make the textured mesh active and pick a different target mesh")
            return {'CANCELLED'}
        mode = context.mode
        if mode == 'EDIT_MESH':
            bpy.ops.object.mode_set(mode='OBJECT')
        a, b = src.data, dst.data
        if len(a.polygons) != len(b.polygons):
            self.report({'ERROR'}, "Different face count, the meshes don't match")
            return {'CANCELLED'}
        b.materials.clear()
        for m in a.materials:
            b.materials.append(m)
        if not b.uv_layers:
            b.uv_layers.new(name="UVMap")
        ua, ub = a.uv_layers.active.data, b.uv_layers.active.data
        bad = 0
        for pa, pb in zip(a.polygons, b.polygons):
            pb.material_index = pa.material_index
            m = {a.loops[li].vertex_index: ua[li].uv.copy() for li in pa.loop_indices}
            for li in pb.loop_indices:
                v = b.loops[li].vertex_index
                if v in m:
                    ub[li].uv = m[v]
                else:
                    bad += 1
        b.update()
        if mode == 'EDIT_MESH':
            bpy.ops.object.mode_set(mode='EDIT')
        if bad:
            self.report({'WARNING'}, f"{bad} corners did not match (topology differs)")
        else:
            self.report({'INFO'}, f"Copied texturing to {dst.name}")
        return {'FINISHED'}


# ------------------------------------------------------------------ UI

class FT_Props(bpy.types.PropertyGroup):
    library: StringProperty(name="Folder", subtype='DIR_PATH', default="//Textures/",
                            update=lambda s, c: scan_library(c, True))
    texture: EnumProperty(name="Texture", items=texture_items)
    projection: EnumProperty(name="Projection", default='VIEW', items=[
        ('VIEW', "From View", "Project from the current viewport angle"),
        ('TOP', "Top (+Z)", ""), ('BOTTOM', "Bottom (-Z)", ""),
        ('FRONT', "Front", ""), ('BACK', "Back", ""),
        ('RIGHT', "Right", ""), ('LEFT', "Left", ""),
        ('FACE', "Per Face", "Each face gets the whole texture"),
        ('KEEP', "Keep UVs", "Only swap the texture"),
    ])
    fit: EnumProperty(name="Fit", default='ASPECT', items=[
        ('ASPECT', "Fit (keep aspect)", "Selection fills the texture without distortion"),
        ('STRETCH', "Stretch", "Selection fills the whole texture"),
        ('WORLD', "Tile (world size)", "Repeat the texture every Tile Size units"),
    ])
    tile_size: FloatProperty(name="Tile Size", default=0.5, min=0.001)
    pixelated: BoolProperty(name="Pixelated (Closest)", default=True,
                            description="Nearest-neighbour filtering for the PS1 look")
    nudge: FloatProperty(name="Step", default=1 / 32, min=0.0001, max=1)
    flat_light: BoolProperty(name="Flat Light", default=True)
    mirror_target: PointerProperty(name="Target", type=bpy.types.Object,
                                   poll=lambda s, o: o.type == 'MESH')


class FT_PT_panel(bpy.types.Panel):
    bl_label = "Flat Texturer"
    bl_space_type = 'VIEW_3D'
    bl_region_type = 'UI'
    bl_category = "Flat Tex"

    def draw(self, context):
        s = context.scene.flat_tex
        L = self.layout
        col = L.column(align=True)
        col.prop(s, "library", text="")
        r = col.row(align=True)
        r.operator("flat_tex.refresh", icon='FILE_REFRESH', text="Reload")
        r.operator("flat_tex.open_folder", icon='FILE_FOLDER', text="Open")
        L.template_icon_view(s, "texture", show_labels=True, scale=7.0, scale_popup=5.0)
        L.prop(s, "texture", text="")

        box = L.box()
        box.prop(s, "projection")
        if s.projection not in ('FACE', 'KEEP'):
            box.prop(s, "fit")
            if s.fit == 'WORLD':
                box.prop(s, "tile_size")
        box.prop(s, "pixelated")
        row = box.row()
        row.scale_y = 1.6
        row.operator("flat_tex.apply", icon='TEXTURE')
        if context.mode != 'EDIT_MESH':
            box.label(text="Tab into Edit Mode and select faces", icon='INFO')

        box = L.box()
        box.label(text="Adjust selected UVs")
        g = box.grid_flow(columns=4, align=True)
        g.operator("flat_tex.uv_xform", text="", icon='LOOP_BACK').action = 'ROT_CCW'
        g.operator("flat_tex.uv_xform", text="", icon='LOOP_FORWARDS').action = 'ROT_CW'
        g.operator("flat_tex.uv_xform", text="Flip U").action = 'FLIP_U'
        g.operator("flat_tex.uv_xform", text="Flip V").action = 'FLIP_V'
        g = box.grid_flow(columns=6, align=True)
        g.operator("flat_tex.uv_xform", text="", icon='TRIA_LEFT').action = 'LEFT'
        g.operator("flat_tex.uv_xform", text="", icon='TRIA_RIGHT').action = 'RIGHT'
        g.operator("flat_tex.uv_xform", text="", icon='TRIA_UP').action = 'UP'
        g.operator("flat_tex.uv_xform", text="", icon='TRIA_DOWN').action = 'DOWN'
        g.operator("flat_tex.uv_xform", text="", icon='ADD').action = 'GROW'
        g.operator("flat_tex.uv_xform", text="", icon='REMOVE').action = 'SHRINK'
        box.prop(s, "nudge")

        box = L.box()
        r = box.row(align=True)
        r.operator("flat_tex.pick", icon='EYEDROPPER', text="Pick")
        r.operator("flat_tex.select_same", icon='RESTRICT_SELECT_OFF', text="Select Same")
        r = box.row(align=True)
        r.operator("flat_tex.show", icon='SHADING_TEXTURE')
        r.prop(s, "flat_light", text="", icon='LIGHT')

        box = L.box()
        box.label(text="Copy to other hand")
        box.prop(s, "mirror_target")
        box.operator("flat_tex.mirror", icon='MOD_MIRROR')


classes = (FT_Props, FT_OT_apply, FT_OT_uv_xform, FT_OT_pick, FT_OT_select_same, FT_OT_refresh,
           FT_OT_open_folder, FT_OT_show, FT_OT_mirror, FT_PT_panel)


def register():
    global _previews
    _previews = bpy.utils.previews.new()
    for c in classes:
        bpy.utils.register_class(c)
    bpy.types.Scene.flat_tex = PointerProperty(type=FT_Props)


def unregister():
    global _previews
    del bpy.types.Scene.flat_tex
    for c in reversed(classes):
        bpy.utils.unregister_class(c)
    if _previews:
        bpy.utils.previews.remove(_previews)
        _previews = None


if __name__ == "__main__":
    register()
