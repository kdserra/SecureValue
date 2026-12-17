#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace SecureValue.Unity
{
	// A native vector field returns the entire first value, even when only one axis
	// was edited. In multi-object mode, give each numeric field its own change check.
	internal abstract class InspectorComponents<T>
	{
		internal abstract int Rows { get; }
		internal abstract void Draw(
			Rect rect,
			GUIContent label,
			T[] values,
			bool mixedPresence,
			Action<int, double> write
		);
		internal abstract T Replace(T value, int component, double number);

		internal void DrawSingle(Rect rect, GUIContent label, T value, Action<T> write)
		{
			Draw(
				rect,
				label,
				new[] { value },
				false,
				(index, number) =>
				{
					value = Replace(value, index, number);
					write(value);
				}
			);
		}

		internal static InspectorComponents<T> Floats(
			string names,
			int columns,
			Func<T, float[]> read,
			Func<float[], T> build
		) => new Fields<float>(names, columns, read, build, EditorGUI.FloatField, n => (float)n);

		internal static InspectorComponents<T> Integers(
			string names,
			int columns,
			Func<T, int[]> read,
			Func<int[], T> build
		) => new Fields<int>(names, columns, read, build, EditorGUI.IntField, n => (int)n);

		internal static InspectorComponents<T> Doubles(
			string names,
			int columns,
			Func<T, double[]> read,
			Func<double[], T> build
		) => new Fields<double>(names, columns, read, build, EditorGUI.DoubleField, n => n);

		private sealed class Fields<TNumber> : InspectorComponents<T>
			where TNumber : struct, IEquatable<TNumber>, IConvertible
		{
			private readonly GUIContent[] labels;
			private readonly int columns;
			private readonly Func<T, TNumber[]> read;
			private readonly Func<TNumber[], T> build;
			private readonly Func<Rect, GUIContent, TNumber, TNumber> drawField;
			private readonly Func<double, TNumber> convert;

			internal override int Rows => (labels.Length + columns - 1) / columns;

			internal Fields(
				string names,
				int columns,
				Func<T, TNumber[]> read,
				Func<TNumber[], T> build,
				Func<Rect, GUIContent, TNumber, TNumber> drawField,
				Func<double, TNumber> convert
			)
			{
				labels = Array.ConvertAll(names.Split(' '), name => new GUIContent(name));
				this.columns = columns;
				this.read = read;
				this.build = build;
				this.drawField = drawField;
				this.convert = convert;
			}

			internal override T Replace(T value, int component, double number)
			{
				var parts = read(value);
				parts[component] = convert(number);
				return build(parts);
			}

			internal override void Draw(
				Rect rect,
				GUIContent label,
				T[] values,
				bool mixedPresence,
				Action<int, double> write
			)
			{
				var firstParts = read(values[0]);
				Span<bool> mixed = stackalloc bool[labels.Length];
				mixed.Clear();
				for (int index = 1; index < values.Length && !mixedPresence; index++)
				{
					var other = read(values[index]);
					for (int i = 0; i < labels.Length; i++)
						mixed[i] |= !firstParts[i].Equals(other[i]);
				}
				float line = EditorGUIUtility.singleLineHeight;
				float stride = line + EditorGUIUtility.standardVerticalSpacing;
				bool header = rect.height >= line + Rows * stride - 0.5f;
				var first = new Rect(rect.x, rect.y, rect.width, line);
				if (header)
				{
					EditorGUI.LabelField(first, label);
					first.y += stride;
					first = EditorGUI.IndentedRect(first);
				}
				else
				{
					first = EditorGUI.PrefixLabel(first, label);
				}
				float width = first.width / columns;
				float oldLabelWidth = EditorGUIUtility.labelWidth;
				int oldIndent = EditorGUI.indentLevel;
				bool oldMixed = EditorGUI.showMixedValue;
				try
				{
					EditorGUI.indentLevel = 0;
					for (int i = 0; i < labels.Length; i++)
					{
						var field = new Rect(
							first.x + i % columns * width,
							first.y + i / columns * stride,
							width - 2,
							line
						);
						EditorGUIUtility.labelWidth = Mathf.Min(
							EditorStyles.label.CalcSize(labels[i]).x + 2,
							width * 0.5f
						);
						TNumber initial = firstParts[i];
						EditorGUI.showMixedValue = oldMixed || mixedPresence || mixed[i];
						EditorGUI.BeginChangeCheck();
						TNumber next = drawField(field, labels[i], initial);
						if (EditorGUI.EndChangeCheck())
						{
							write(i, next.ToDouble(null));
						}
					}
				}
				finally
				{
					EditorGUI.showMixedValue = oldMixed;
					EditorGUI.indentLevel = oldIndent;
					EditorGUIUtility.labelWidth = oldLabelWidth;
				}
			}
		}
	}
}
#endif
