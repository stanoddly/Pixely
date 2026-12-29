#!/usr/bin/env python3
"""Writes Content/models/Column.glb, a column that bends, on a base. Both have a normal map of raised studs.

The base has TANGENT. The column has none, and its texture is mirrored on one half, so the loader generates its tangents and splits the
vertices where the halves meet. Needs only Python's standard library:

    python3 create_column.py
"""

import json
import math
import pathlib
import struct
import zlib

SIDES = 8
RINGS = 12
RADIUS = 0.2
HEIGHT = 1.0
BASE_SIZE = 0.6
BASE_HEIGHT = 0.2
TEXTURE_SIZE = 128
STUDS = 2

binary = bytearray()
gltf = {"asset": {"version": "2.0", "generator": "create_column.py"}, "buffers": [], "bufferViews": [], "accessors": []}


def add_view(data):
    while len(binary) % 4:
        binary.append(0)
    gltf["bufferViews"].append({"buffer": 0, "byteOffset": len(binary), "byteLength": len(data)})
    binary.extend(data)
    return len(gltf["bufferViews"]) - 1


def add_accessor(rows, kind, bounds=False, integer=False):
    values = [value for row in rows for value in row]
    data = struct.pack(f"<{len(values)}{'H' if integer else 'f'}", *values)
    accessor = {"bufferView": add_view(data), "componentType": 5123 if integer else 5126, "type": kind, "count": len(rows)}
    if bounds:
        # The bounds must be the exact floats in the buffer.
        stored = [struct.unpack("<f", struct.pack("<f", value))[0] for value in values]
        width = len(rows[0])
        accessor["min"] = [min(stored[i::width]) for i in range(width)]
        accessor["max"] = [max(stored[i::width]) for i in range(width)]
    gltf["accessors"].append(accessor)
    return len(gltf["accessors"]) - 1


def create_normal_map():
    """Rows of domes. X points right and Y up the image, whose rows run downward."""
    rows = bytearray()
    for y in range(TEXTURE_SIZE):
        rows.append(0)
        for x in range(TEXTURE_SIZE):
            dx = (((x + 0.5) / TEXTURE_SIZE * STUDS) % 1 - 0.5) / 0.38
            dy = -(((y + 0.5) / TEXTURE_SIZE * STUDS) % 1 - 0.5) / 0.38
            distance = dx * dx + dy * dy
            # A dome that meets the surface at about 50 degrees.
            normal = (0.77 * dx, 0.77 * dy, math.sqrt(1 - 0.77 * 0.77 * distance)) if distance < 1 else (0, 0, 1)
            rows.extend(round((value * 0.5 + 0.5) * 255) for value in normal)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    header = struct.pack(">IIBBBBB", TEXTURE_SIZE, TEXTURE_SIZE, 8, 2, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + chunk(b"IEND", b"")


def create_column():
    positions, normals, tex_coords, joints, weights, indices = [], [], [], [], [], []
    for ring in range(RINGS + 1):
        height = HEIGHT * ring / RINGS
        # The upper joint takes over smoothly around the middle.
        blend = min(max((ring / RINGS - 0.25) / 0.5, 0), 1)
        upper = blend * blend * (3 - 2 * blend)
        for side in range(SIDES):
            angle = 2 * math.pi * side / SIDES
            normals.append((math.sin(angle), 0, math.cos(angle)))
            positions.append((RADIUS * math.sin(angle), height, RADIUS * math.cos(angle)))
            # U grows from the front to the back on both sides, so the texture is mirrored on one of them.
            tex_coords.append((2 * min(side, SIDES - side) / SIDES, 2 * (1 - ring / RINGS)))
            joints.append((0, 1, 0, 0))
            weights.append((1 - upper, upper, 0, 0))
    for ring in range(RINGS):
        for side in range(SIDES):
            lower, lower_next = ring * SIDES + side, ring * SIDES + (side + 1) % SIDES
            upper, upper_next = lower + SIDES, lower_next + SIDES
            indices += [lower, lower_next, upper_next, lower, upper_next, upper]

    top = len(positions)
    for side in range(SIDES):
        angle = 2 * math.pi * side / SIDES
        x, z = math.sin(angle), math.cos(angle)
        positions.append((RADIUS * x, HEIGHT, RADIUS * z))
        normals.append((0, 1, 0))
        tex_coords.append((0.5 + 0.5 * x, 0.5 + 0.5 * z))
        joints.append((0, 1, 0, 0))
        weights.append((0, 1, 0, 0))
    for side in range(1, SIDES - 1):
        indices += [top, top + side, top + side + 1]

    return {
        "attributes": {
            "POSITION": add_accessor(positions, "VEC3", bounds=True),
            "NORMAL": add_accessor(normals, "VEC3"),
            "TEXCOORD_0": add_accessor(tex_coords, "VEC2"),
            "JOINTS_0": add_accessor(joints, "VEC4", integer=True),
            "WEIGHTS_0": add_accessor(weights, "VEC4"),
        },
        "indices": add_accessor([(index,) for index in indices], "SCALAR", integer=True),
        "material": 0,
    }


def create_base():
    positions, normals, tex_coords, tangents, indices = [], [], [], [], []
    half = (BASE_SIZE / 2, BASE_HEIGHT / 2, BASE_SIZE / 2)
    # Each face's normal, and the directions of the texture's right and up.
    faces = [
        ((0, 0, 1), (1, 0, 0), (0, 1, 0)),
        ((0, 0, -1), (-1, 0, 0), (0, 1, 0)),
        ((1, 0, 0), (0, 0, -1), (0, 1, 0)),
        ((-1, 0, 0), (0, 0, 1), (0, 1, 0)),
        ((0, 1, 0), (1, 0, 0), (0, 0, -1)),
        ((0, -1, 0), (1, 0, 0), (0, 0, 1)),
    ]
    for normal, right, up in faces:
        first = len(positions)
        height = 0.5 if normal[1] == 0 else 1.5
        for horizontal, vertical in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            corner = [(normal[i] + horizontal * right[i] + vertical * up[i]) * half[i] for i in range(3)]
            positions.append((corner[0], corner[1] + half[1], corner[2]))
            normals.append(normal)
            tex_coords.append((0.75 * (1 + horizontal), 0.5 * height * (1 - vertical)))
            tangents.append((*right, 1))
        indices += [first, first + 1, first + 2, first, first + 2, first + 3]

    return {
        "attributes": {
            "POSITION": add_accessor(positions, "VEC3", bounds=True),
            "NORMAL": add_accessor(normals, "VEC3"),
            "TEXCOORD_0": add_accessor(tex_coords, "VEC2"),
            "TANGENT": add_accessor(tangents, "VEC4"),
        },
        "indices": add_accessor([(index,) for index in indices], "SCALAR", integer=True),
        "material": 1,
    }


def create_model():
    bend = HEIGHT / 2
    times = [(4 * key / 16,) for key in range(17)]
    angles = [0.6 * math.sin(2 * math.pi * key / 16) for key in range(17)]
    rotations = [(0, 0, math.sin(angle / 2), math.cos(angle / 2)) for angle in angles]
    # Matrices are column-major, so the translation comes last.
    inverse_binds = [(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, y, 0, 1) for y in (0, -bend)]

    gltf["images"] = [{"name": "Studs", "bufferView": add_view(create_normal_map()), "mimeType": "image/png"}]
    gltf["samplers"] = [{"magFilter": 9729, "minFilter": 9987}]
    gltf["textures"] = [{"source": 0, "sampler": 0}]
    gltf["materials"] = [
        {"name": name, "normalTexture": {"index": 0}, "pbrMetallicRoughness": {"baseColorFactor": color}}
        for name, color in (("Column", [0.55, 0.3, 0.12, 1]), ("Base", [0.2, 0.3, 0.4, 1]))
    ]
    gltf["meshes"] = [{"name": "Column", "primitives": [create_column()]}, {"name": "Base", "primitives": [create_base()]}]
    gltf["skins"] = [{"joints": [2, 3], "inverseBindMatrices": add_accessor(inverse_binds, "MAT4")}]
    gltf["animations"] = [{
        "name": "Sway",
        "channels": [{"sampler": 0, "target": {"node": 3, "path": "rotation"}}],
        "samplers": [{"input": add_accessor(times, "SCALAR", bounds=True), "output": add_accessor(rotations, "VEC4")}],
    }]
    gltf["nodes"] = [
        {"name": "Column", "mesh": 0, "skin": 0},
        {"name": "Base", "mesh": 1},
        {"name": "Lower", "translation": [0, BASE_HEIGHT, 0], "children": [3]},
        {"name": "Upper", "translation": [0, bend, 0]},
    ]
    gltf["scenes"] = [{"nodes": [0, 1, 2]}]
    gltf["scene"] = 0


def write(path):
    while len(binary) % 4:
        binary.append(0)
    gltf["buffers"].append({"byteLength": len(binary)})
    text = json.dumps(gltf, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    chunks = struct.pack("<II", len(text), 0x4E4F534A) + text + struct.pack("<II", len(binary), 0x004E4942) + bytes(binary)
    path.write_bytes(struct.pack("<4sII", b"glTF", 2, 12 + len(chunks)) + chunks)


create_model()
write(pathlib.Path(__file__).parent / "Content" / "models" / "Column.glb")
