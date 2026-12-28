"""Conversions Blender (metres, main droite) <-> Unreal (centimetres, main gauche).

L'axe Y est inverse entre les deux. Aucune dependance a Blender ici, pour rester testable seul.
"""
import math

import numpy as np

FLIP = np.diag([1.0, -1.0, 1.0])


def rotator_to_matrix(pitch, yaw, roll):
    """Matrice 3x3 (axes en colonnes) equivalente au FRotator d'Unreal, en degres."""
    sp, cp = math.sin(math.radians(pitch)), math.cos(math.radians(pitch))
    sy, cy = math.sin(math.radians(yaw)), math.cos(math.radians(yaw))
    sr, cr = math.sin(math.radians(roll)), math.cos(math.radians(roll))
    return np.array([
        [cp * cy, sr * sp * cy - cr * sy, -(cr * sp * cy + sr * sy)],
        [cp * sy, sr * sp * sy + cr * cy, cy * sr - cr * sp * sy],
        [sp, -sr * cp, cr * cp],
    ])


def matrix_to_rotator(m):
    x, y, z = m[:, 0], m[:, 1], m[:, 2]
    pitch = math.degrees(math.atan2(x[2], math.hypot(x[0], x[1])))
    yaw = math.degrees(math.atan2(x[1], x[0]))
    side = rotator_to_matrix(pitch, yaw, 0.0)[:, 1]
    roll = math.degrees(math.atan2(float(z @ side), float(y @ side)))
    return pitch, yaw, roll


def unreal_to_blender(position, rotation, scale, origin):
    """Renvoie la matrice monde 4x4 de Blender. origin : point Unreal place au centre de la scene."""
    rot = rotator_to_matrix(rotation["pitch"], rotation["yaw"], rotation["roll"])
    linear = FLIP @ rot @ np.diag([scale["x"], scale["y"], scale["z"]]) @ FLIP
    out = np.eye(4)
    out[:3, :3] = linear
    out[0, 3] = (position["x"] - origin[0]) / 100.0
    out[1, 3] = -(position["y"] - origin[1]) / 100.0
    out[2, 3] = (position["z"] - origin[2]) / 100.0
    return out


def blender_to_unreal(matrix, origin):
    """Renvoie (position, rotation, scale, cisaille)."""
    m = np.asarray(matrix, dtype=float)
    linear = FLIP @ m[:3, :3] @ FLIP
    scale = np.linalg.norm(linear, axis=0)
    if np.any(scale < 1e-9):
        raise ValueError("une des echelles vaut zero")
    axes = linear / scale
    if np.linalg.det(axes) < 0:  # objet en miroir
        scale[0] = -scale[0]
        axes[:, 0] = -axes[:, 0]
    sheared = bool(np.max(np.abs(axes.T @ axes - np.eye(3))) > 1e-3)
    pitch, yaw, roll = matrix_to_rotator(axes)
    position = {
        "x": round(m[0, 3] * 100.0 + origin[0], 3),
        "y": round(-m[1, 3] * 100.0 + origin[1], 3),
        "z": round(m[2, 3] * 100.0 + origin[2], 3),
    }
    rotation = {"pitch": round(pitch, 4), "yaw": round(yaw, 4), "roll": round(roll, 4)}
    return position, rotation, dict(zip("xyz", (round(float(s), 5) for s in scale))), sheared


def same_transform(a, b, dist=0.5, size=0.002):
    """Compare deux matrices Blender : tolerance de 0,5 cm sur la position."""
    a, b = np.asarray(a, dtype=float), np.asarray(b, dtype=float)
    return (np.linalg.norm(a[:3, 3] - b[:3, 3]) * 100.0 <= dist
            and np.max(np.abs(a[:3, :3] - b[:3, :3])) <= size)


def estimate_local_box(samples):
    """Retrouve la boite locale d'un mesh depuis les boites monde de ses exemplaires.

    samples : liste de (rotation 3x3, echelle, position, centre, demi-taille), en cm Unreal.
    Renvoie (centre, demi-taille) en cm locaux, ou None.
    """
    if not samples:
        return None
    rows, rhs, centers = [], [], []
    for rot, scale, pos, center, extent in samples:
        s = np.where(np.abs(scale) < 1e-6, 1.0, scale)
        rows.append(np.abs(rot * s))
        rhs.append(extent)
        centers.append((rot.T @ (np.asarray(center) - np.asarray(pos))) / s)
    a, b = np.vstack(rows), np.concatenate(rhs)
    half, _, rank, _ = np.linalg.lstsq(a, b, rcond=1e-2)
    if rank < 3 or np.any(half <= 0):
        half = np.asarray(samples[0][4]) / np.maximum(np.abs(samples[0][1]), 1e-6)
    return np.median(np.array(centers), axis=0), np.maximum(half, 1.0)
