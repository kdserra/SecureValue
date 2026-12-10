#nullable enable
#if UNITY_EDITOR
using System;
using UnityEditor;
#if UNITY_2021_2_OR_NEWER
using UnityEditor.Build;
#endif

namespace SecureValue.Unity
{
	[InitializeOnLoad]
	internal static class DefineSymbolInitializerUnity
	{
		private static readonly string[] Symbols = { "SECUREVALUE" };

		static DefineSymbolInitializerUnity()
		{
#if UNITY_2021_2_OR_NEWER
			// Server shares the Standalone group, which maps to the desktop target.
			AddDefines(NamedBuildTarget.Server);
#endif
			foreach (BuildTargetGroup group in Enum.GetValues(typeof(BuildTargetGroup)))
			{
				if (group == BuildTargetGroup.Unknown)
					continue;

				try
				{
#if UNITY_2021_2_OR_NEWER
					var target = NamedBuildTarget.FromBuildTargetGroup(group);
					if (target != NamedBuildTarget.Unknown)
						AddDefines(target);
#else
					AddDefines(group);
#endif
				}
				catch (ArgumentException)
				{
					// Unsupported build target group.
				}
			}
		}

#if UNITY_2021_2_OR_NEWER
		private static void AddDefines(NamedBuildTarget target)
		{
			var defines = GetDefines(target).Split(';');
			var updated = false;

			foreach (var symbol in Symbols)
			{
				if (Array.IndexOf(defines, symbol) >= 0)
					continue;

				Array.Resize(ref defines, defines.Length + 1);
				defines[defines.Length - 1] = symbol;
				updated = true;
			}

			if (updated)
				SetDefines(target, string.Join(";", defines));
		}

		private static string GetDefines(NamedBuildTarget target)
		{
			return PlayerSettings.GetScriptingDefineSymbols(target);
		}

		private static void SetDefines(NamedBuildTarget target, string defines)
		{
			PlayerSettings.SetScriptingDefineSymbols(target, defines);
		}
#else
		private static void AddDefines(BuildTargetGroup group)
		{
			var defines = GetDefines(group).Split(';');
			var updated = false;

			foreach (var symbol in Symbols)
			{
				if (Array.IndexOf(defines, symbol) >= 0)
					continue;

				Array.Resize(ref defines, defines.Length + 1);
				defines[defines.Length - 1] = symbol;
				updated = true;
			}

			if (updated)
				SetDefines(group, string.Join(";", defines));
		}

		private static string GetDefines(BuildTargetGroup group)
		{
			return PlayerSettings.GetScriptingDefineSymbolsForGroup(group);
		}

		private static void SetDefines(BuildTargetGroup group, string defines)
		{
			PlayerSettings.SetScriptingDefineSymbolsForGroup(group, defines);
		}
#endif
	}
}
#endif
