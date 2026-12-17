#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace SecureValue.Unity
{
	/// <summary>
	/// Draws the live wrapper's value and replaces the wrapper when edited.
	/// </summary>
	internal abstract class SecureValueDrawer<TWrapper, TValue> : PropertyDrawer
		where TWrapper : struct, ISecureSerialization
	{
		private string cachedPath;
		private string[] pathParts;
		private readonly Dictionary<(Type, string), FieldInfo> fields = new();
		private TValue[] componentBuffer;

		protected abstract TValue Get(TWrapper wrapper);
		protected abstract TWrapper SetValue(TValue value);
		protected virtual InspectorComponents<TValue> Components => null;

		protected virtual bool SameDisplay(TValue first, TValue other) =>
			EqualityComparer<TValue>.Default.Equals(first, other);

		protected abstract void DrawControl(
			Rect position,
			GUIContent label,
			TValue value,
			Action<TValue> write
		);

		/// <summary>
		/// Draws one native control for the decrypted value; writes re-encrypt
		/// through the live wrapper (never through the serialized words).
		/// Stale saved words display the type default instead of throwing.
		/// </summary>
		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			UnityEngine.Object target = property.serializedObject.targetObject;
			if (target == null)
			{
				return;
			}
			string path = property.propertyPath;
			if (cachedPath != path)
			{
				pathParts = path.Split('.');
				cachedPath = path;
			}
			var parts = pathParts;
			TWrapper wrapper = default;
			if (!TryAccess(target, parts, 0, null, ref wrapper))
			{
				return;
			}
			TValue value = DisplayValue(wrapper);
			var selection = property.serializedObject.isEditingMultipleObjects
				? property.serializedObject.targetObjects
				: null;
			bool previousMixed = EditorGUI.showMixedValue;
			TValue[] values = null;
			try
			{
				if (selection != null)
				{
					var components = Components;
					if (components != null)
					{
						values =
							componentBuffer?.Length == selection.Length
								? componentBuffer
								: new TValue[selection.Length];
						// A nested Inspector draw must get its own buffer.
						componentBuffer = null;
					}
					bool mixedPresence = false;
					for (int i = 0; i < selection.Length; i++)
					{
						var selected = selection[i];
						if (ReferenceEquals(selected, target))
						{
							if (values != null)
								values[i] = value;
							continue;
						}
						TWrapper other = default;
						if (selected == null || !TryAccess(selected, parts, 0, null, ref other))
						{
							return;
						}
						TValue display = DisplayValue(other);
						mixedPresence |= wrapper.IsUnset != other.IsUnset;
						if (values != null)
						{
							values[i] = display;
						}
						else if (mixedPresence || !SameDisplay(value, display))
						{
							EditorGUI.showMixedValue = true;
						}
					}
					if (components != null)
					{
						DrawComponents(
							position,
							label,
							values,
							mixedPresence,
							(index, number) =>
								ApplyEdit(
									selection,
									parts,
									current =>
										SetValue(
											components.Replace(DisplayValue(current), index, number)
										)
								)
						);
						return;
					}
				}
				void Write(TValue v) =>
					ApplyEdit(selection ?? new[] { target }, parts, _ => SetValue(v));

				if (!EditorGUIUtility.wideMode && Components != null)
				{
					Components.DrawSingle(position, label, value, Write);
				}
				else
				{
					DrawControl(position, label, value, Write);
				}
			}
			finally
			{
				EditorGUI.showMixedValue = previousMixed;
				if (values != null)
				{
					Array.Clear(values, 0, values.Length);
					componentBuffer = values;
				}
			}
		}

		protected virtual void DrawComponents(
			Rect position,
			GUIContent label,
			TValue[] values,
			bool mixedPresence,
			Action<int, double> write
		) => Components.Draw(position, label, values, mixedPresence, write);

		private void ApplyEdit(
			UnityEngine.Object[] targets,
			string[] parts,
			Func<TWrapper, TWrapper> edit
		)
		{
			Undo.RecordObjects(targets, "Edit Secure Value");
			foreach (var target in targets)
			{
				TWrapper current = default;
				if (TryAccess(target, parts, 0, edit, ref current))
				{
					PrefabUtility.RecordPrefabInstancePropertyModifications(target);
					EditorUtility.SetDirty(target);
				}
			}
		}

		private TValue DisplayValue(TWrapper wrapper)
		{
			try
			{
				return wrapper.IsUnset ? default(TValue) : Get(wrapper);
			}
			catch (Exception)
			{
				// Saved words from an older layout can decode to invalid values
				// (e.g. decimal scale, UTC offset): display the default instead.
				// Runtime reads keep strict tamper-detection.
				return default(TValue);
			}
		}

		// SerializedProperty uses "Array.data[i]" for both arrays and lists.
		private bool TryAccess(
			object owner,
			string[] parts,
			int offset,
			Func<TWrapper, TWrapper> edit,
			ref TWrapper value
		)
		{
			FieldInfo field = null;
			IList list = null;
			int index = 0;
			object child;
			if (owner is IList elements && parts[offset] == "Array" && offset + 1 < parts.Length)
			{
				string element = parts[++offset];
				if (
					!element.StartsWith("data[", StringComparison.Ordinal)
					|| !element.EndsWith("]", StringComparison.Ordinal)
					|| !int.TryParse(element.AsSpan(5, element.Length - 6), out index)
					|| index < 0
					|| index >= elements.Count
				)
				{
					return false;
				}
				list = elements;
				child = list[index];
			}
			else
			{
				field =
					offset == parts.Length - 1
					&& fieldInfo?.DeclaringType.IsInstanceOfType(owner) == true
						? fieldInfo
						: null;
				if (
					field == null
					&& !fields.TryGetValue((owner.GetType(), parts[offset]), out field)
				)
				{
					for (Type type = owner.GetType(); type != null; type = type.BaseType)
					{
						field = type.GetField(
							parts[offset],
							BindingFlags.Instance
								| BindingFlags.Public
								| BindingFlags.NonPublic
								| BindingFlags.DeclaredOnly
						);
						if (field != null)
						{
							fields.Add((owner.GetType(), parts[offset]), field);
							break;
						}
					}
				}
				if (field == null)
				{
					return false;
				}
				child = field.GetValue(owner);
			}

			if (offset == parts.Length - 1)
			{
				if (!(child is TWrapper current))
				{
					return false;
				}
				if (edit == null)
				{
					value = current;
					return true;
				}
				child = edit(current);
			}
			else
			{
				if (child == null || !TryAccess(child, parts, offset + 1, edit, ref value))
				{
					return false;
				}
				// Reflection boxes structs. Copy each changed struct back into its parent.
				if (edit == null || !child.GetType().IsValueType)
				{
					return true;
				}
			}
			if (list != null)
			{
				list[index] = child;
			}
			else
			{
				field.SetValue(owner, child);
			}
			return true;
		}

		protected virtual int ControlLines => 1;

		public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
			HeightForLines(
				!EditorGUIUtility.wideMode && Components != null
					? 1 + Components.Rows
					: ControlLines
			);

		/// <summary>Total height for a drawer spanning <paramref name="lines"/> control rows.</summary>
		protected static float HeightForLines(int lines) =>
			EditorGUIUtility.singleLineHeight * lines
			+ EditorGUIUtility.standardVerticalSpacing * (lines - 1);

		/// <summary>Row <paramref name="row"/> (0-based) of a multi-line drawer rect.</summary>
		protected static Rect RowRect(Rect position, int row) =>
			new Rect(
				position.x,
				position.y
					+ row
						* (
							EditorGUIUtility.singleLineHeight
							+ EditorGUIUtility.standardVerticalSpacing
						),
				position.width,
				EditorGUIUtility.singleLineHeight
			);
	}
}
#endif
