#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using SecureValue;
using System.Globalization;

namespace SecureValue.Unity
{
	/// <summary>Edits the position and dimensions of a <see cref="SecureRectInt"/> as integers.</summary>
	[CustomPropertyDrawer(typeof(SecureRectInt))]
	internal class SecureRectIntUnityDrawer : SecureValueDrawer<SecureRectInt, RectInt>
	{
		protected override InspectorComponents<RectInt> Components => ComponentLayouts.RectInt;

		protected override RectInt Get(SecureRectInt wrapper) => wrapper;

		protected override SecureRectInt SetValue(RectInt value) => value;

		protected override void DrawControl(
			Rect position,
			GUIContent label,
			RectInt value,
			Action<RectInt> write
		)
		{
			Components.DrawSingle(position, label, value, write);
		}
	}
}
#endif
