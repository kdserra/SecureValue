#if UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using UnityEngine;
using N = System.Numerics;

namespace SecureValue.Unity
{
	internal static class ComponentLayouts
	{
		internal static readonly InspectorComponents<Vector2> Vector2 =
			InspectorComponents<Vector2>.Floats(
				"X Y",
				2,
				v => new[] { v.x, v.y },
				p => new Vector2(p[0], p[1])
			);

		internal static readonly InspectorComponents<Vector2Int> Vector2Int =
			InspectorComponents<Vector2Int>.Integers(
				"X Y",
				2,
				v => new[] { v.x, v.y },
				p => new Vector2Int(p[0], p[1])
			);

		internal static readonly InspectorComponents<Vector3> Vector3 =
			InspectorComponents<Vector3>.Floats(
				"X Y Z",
				3,
				v => new[] { v.x, v.y, v.z },
				p => new Vector3(p[0], p[1], p[2])
			);

		internal static readonly InspectorComponents<Vector3Int> Vector3Int =
			InspectorComponents<Vector3Int>.Integers(
				"X Y Z",
				3,
				v => new[] { v.x, v.y, v.z },
				p => new Vector3Int(p[0], p[1], p[2])
			);

		internal static readonly InspectorComponents<Vector4> Vector4 =
			InspectorComponents<Vector4>.Floats(
				"X Y Z W",
				4,
				v => new[] { v.x, v.y, v.z, v.w },
				p => new Vector4(p[0], p[1], p[2], p[3])
			);

		internal static readonly InspectorComponents<Quaternion> Quaternion =
			InspectorComponents<Quaternion>.Floats(
				"X Y Z W",
				4,
				v => new[] { v.x, v.y, v.z, v.w },
				p => new Quaternion(p[0], p[1], p[2], p[3])
			);

		internal static readonly InspectorComponents<N.Quaternion> NumericsQuaternion =
			InspectorComponents<N.Quaternion>.Floats(
				"X Y Z W",
				4,
				v => new[] { v.X, v.Y, v.Z, v.W },
				p => new N.Quaternion(p[0], p[1], p[2], p[3])
			);

		internal static readonly InspectorComponents<Rect> Rect = InspectorComponents<Rect>.Floats(
			"X Y W H",
			4,
			v => new[] { v.x, v.y, v.width, v.height },
			p => new Rect(p[0], p[1], p[2], p[3])
		);

		internal static readonly InspectorComponents<RectInt> RectInt =
			InspectorComponents<RectInt>.Integers(
				"X Y W H",
				4,
				v => new[] { v.x, v.y, v.width, v.height },
				p => new RectInt(p[0], p[1], p[2], p[3])
			);

		internal static readonly InspectorComponents<Bounds> Bounds =
			InspectorComponents<Bounds>.Floats(
				"Cx Cy Cz Ex Ey Ez",
				3,
				v =>
					new[]
					{
						v.center.x,
						v.center.y,
						v.center.z,
						v.extents.x,
						v.extents.y,
						v.extents.z,
					},
				p => new Bounds
				{
					center = new Vector3(p[0], p[1], p[2]),
					extents = new Vector3(p[3], p[4], p[5]),
				}
			);

		internal static readonly InspectorComponents<BoundsInt> BoundsInt =
			InspectorComponents<BoundsInt>.Integers(
				"X Y Z Sx Sy Sz",
				3,
				v =>
					new[]
					{
						v.position.x,
						v.position.y,
						v.position.z,
						v.size.x,
						v.size.y,
						v.size.z,
					},
				p => new BoundsInt(
					new Vector3Int(p[0], p[1], p[2]),
					new Vector3Int(p[3], p[4], p[5])
				)
			);

		internal static readonly InspectorComponents<Ray> Ray = InspectorComponents<Ray>.Floats(
			"Ox Oy Oz Dx Dy Dz",
			3,
			v =>
				new[]
				{
					v.origin.x,
					v.origin.y,
					v.origin.z,
					v.direction.x,
					v.direction.y,
					v.direction.z,
				},
			BuildRay
		);

		internal static readonly InspectorComponents<Plane> Plane =
			InspectorComponents<Plane>.Floats(
				"Nx Ny Nz D",
				4,
				v => new[] { v.normal.x, v.normal.y, v.normal.z, v.distance },
				p => new Plane { normal = new Vector3(p[0], p[1], p[2]), distance = p[3] }
			);

		internal static readonly InspectorComponents<N.Plane> NumericsPlane =
			InspectorComponents<N.Plane>.Floats(
				"Nx Ny Nz D",
				3,
				v => new[] { v.Normal.X, v.Normal.Y, v.Normal.Z, v.D },
				p => new N.Plane(p[0], p[1], p[2], p[3])
			);

		internal static readonly InspectorComponents<N.Complex> Complex =
			InspectorComponents<N.Complex>.Doubles(
				"Re Im",
				2,
				v => new[] { v.Real, v.Imaginary },
				p => new N.Complex(p[0], p[1])
			);

		internal static readonly InspectorComponents<N.Matrix3x2> Matrix3x2 =
			InspectorComponents<N.Matrix3x2>.Floats(
				"M11 M12 M21 M22 M31 M32",
				3,
				v => new[] { v.M11, v.M12, v.M21, v.M22, v.M31, v.M32 },
				p => new N.Matrix3x2(p[0], p[1], p[2], p[3], p[4], p[5])
			);

		internal static readonly InspectorComponents<N.Matrix4x4> NumericsMatrix4x4 =
			InspectorComponents<N.Matrix4x4>.Floats(
				"M11 M12 M13 M14 M21 M22 M23 M24 M31 M32 M33 M34 M41 M42 M43 M44",
				4,
				v =>
					new[]
					{
						v.M11,
						v.M12,
						v.M13,
						v.M14,
						v.M21,
						v.M22,
						v.M23,
						v.M24,
						v.M31,
						v.M32,
						v.M33,
						v.M34,
						v.M41,
						v.M42,
						v.M43,
						v.M44,
					},
				p => new N.Matrix4x4(
					p[0],
					p[1],
					p[2],
					p[3],
					p[4],
					p[5],
					p[6],
					p[7],
					p[8],
					p[9],
					p[10],
					p[11],
					p[12],
					p[13],
					p[14],
					p[15]
				)
			);

		internal static readonly InspectorComponents<Matrix4x4> Matrix4x4 =
			InspectorComponents<Matrix4x4>.Floats(
				"m00 m01 m02 m03 m10 m11 m12 m13 m20 m21 m22 m23 m30 m31 m32 m33",
				4,
				v =>
					new[]
					{
						v.m00,
						v.m01,
						v.m02,
						v.m03,
						v.m10,
						v.m11,
						v.m12,
						v.m13,
						v.m20,
						v.m21,
						v.m22,
						v.m23,
						v.m30,
						v.m31,
						v.m32,
						v.m33,
					},
				BuildMatrix
			);

		private static Ray BuildRay(float[] components)
		{
			// The public direction setter normalizes. Keep all six components verbatim.
			Ray ray = default;
			components
				.AsSpan()
				.CopyTo(MemoryMarshal.Cast<Ray, float>(MemoryMarshal.CreateSpan(ref ray, 1)));
			return ray;
		}

		private static Matrix4x4 BuildMatrix(float[] components)
		{
			Matrix4x4 matrix = default;
			for (int row = 0; row < 4; row++)
			{
				for (int column = 0; column < 4; column++)
				{
					matrix[row, column] = components[4 * row + column];
				}
			}
			return matrix;
		}
	}
}
#endif
