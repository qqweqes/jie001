using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Gssoft.Gscad.DatabaseServices;

namespace CadPlugins.Services
{
    /// <summary>
    /// 浩辰 CAD 动态块参照「特性 → 自定义」参数读写。
    /// 与 grxsdk 中 <c>GcDbDynBlockReference::getBlockProperties</c> / <c>GcDbDynBlockReferenceProperty::setValue</c> 对应；
    /// 托管 API 命名可能随版本变化，故通过反射兼容多种属性集合名与 <c>SetValue</c> 重载。
    /// </summary>
    internal static class GstarDynamicBlockPropertyHelper
    {
        private static readonly string[] BlockReferenceCollectionPropertyNames =
        {
            "DynamicBlockReferencePropertyCollection",
            "DynamicProperties",
            "DynamicBlockProperties",
        };

        /// <summary>将当前参照上可见的动态属性合并到字典（同名后写覆盖）。</summary>
        public static void MergeInto(BlockReference br, Dictionary<string, string> tagToValue)
        {
            if (br == null || tagToValue == null) return;
            try
            {
                foreach (var pair in EnumerateNameValuePairs(br))
                {
                    if (string.IsNullOrWhiteSpace(pair.Value)) continue;
                    tagToValue[pair.Key] = pair.Value.Trim();
                }
            }
            catch
            {
                // 非动态块或 API 差异
            }
        }

        /// <summary>按动态参数名（特性面板「自定义」左侧名称）写入字符串值。</summary>
        public static bool TrySet(BlockReference br, string propertyName, string stringValue)
        {
            if (br == null || string.IsNullOrWhiteSpace(propertyName)) return false;
            try
            {
                var coll = GetDynamicPropertyCollection(br);
                if (coll == null) return false;

                foreach (var prop in IterateCollection(coll))
                {
                    if (prop == null) continue;
                    var pType = prop.GetType();
                    if (IsReadOnlyDynamicProperty(prop, pType)) continue;

                    var pName = GetDynamicPropertyDisplayName(prop, pType);
                    if (string.IsNullOrEmpty(pName) ||
                        !string.Equals(pName, propertyName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (TryAssignDynamicPropertyValue(prop, pType, stringValue))
                        return true;
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        private static IEnumerable<KeyValuePair<string, string>> EnumerateNameValuePairs(BlockReference br)
        {
            var coll = GetDynamicPropertyCollection(br);
            if (coll == null) yield break;

            foreach (var prop in IterateCollection(coll))
            {
                if (prop == null) continue;
                var pType = prop.GetType();
                var pName = GetDynamicPropertyDisplayName(prop, pType);
                if (string.IsNullOrEmpty(pName)) continue;
                var pVal = pType.GetProperty("Value")?.GetValue(prop);
                var strVal = pVal == null ? "" : pVal.ToString();
                if (!string.IsNullOrWhiteSpace(strVal))
                    yield return new KeyValuePair<string, string>(pName, strVal);
            }
        }

        private static object GetDynamicPropertyCollection(BlockReference br)
        {
            var brType = br.GetType();
            foreach (var name in BlockReferenceCollectionPropertyNames)
            {
                var pi = brType.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (pi == null) continue;
                var v = pi.GetValue(br, null);
                if (v != null) return v;
            }

            foreach (var pi in brType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (pi.GetIndexParameters().Length != 0) continue;
                var t = pi.PropertyType?.Name ?? "";
                if (t.IndexOf("Dynamic", StringComparison.Ordinal) < 0) continue;
                if (t.IndexOf("Collection", StringComparison.Ordinal) < 0 &&
                    t.IndexOf("Properties", StringComparison.Ordinal) < 0) continue;
                var v = pi.GetValue(br, null);
                if (v != null) return v;
            }

            return null;
        }

        private static IEnumerable IterateCollection(object propColl)
        {
            if (propColl is IEnumerable enumerable)
            {
                foreach (var o in enumerable)
                    yield return o;
                yield break;
            }

            var enumeratorMethod = propColl.GetType().GetMethod("GetEnumerator");
            if (enumeratorMethod == null) yield break;
            var enumerator = enumeratorMethod.Invoke(propColl, null);
            if (enumerator == null) yield break;
            var moveNext = enumerator.GetType().GetMethod("MoveNext");
            var current = enumerator.GetType().GetProperty("Current");
            if (moveNext == null || current == null) yield break;
            while ((bool)moveNext.Invoke(enumerator, null))
                yield return current.GetValue(enumerator);
        }

        private static string GetDynamicPropertyDisplayName(object prop, Type pType)
        {
            var s = pType.GetProperty("PropertyName")?.GetValue(prop) as string
                ?? pType.GetProperty("Name")?.GetValue(prop) as string;
            if (!string.IsNullOrEmpty(s)) return s;

            var m = pType.GetMethod("getPropertyName", BindingFlags.Public | BindingFlags.Instance);
            if (m != null && m.GetParameters().Length == 0)
                return m.Invoke(prop, null) as string;

            m = pType.GetMethod("propertyName", BindingFlags.Public | BindingFlags.Instance);
            if (m != null && m.GetParameters().Length == 0)
                return m.Invoke(prop, null) as string;

            return null;
        }

        private static bool IsReadOnlyDynamicProperty(object prop, Type pType)
        {
            var ro = pType.GetProperty("ReadOnly")?.GetValue(prop);
            if (ro is bool b && b) return true;
            var iro = pType.GetProperty("IsReadOnly")?.GetValue(prop);
            return iro is bool b2 && b2;
        }

        private static bool TryAssignDynamicPropertyValue(object prop, Type pType, string stringValue)
        {
            var valueProp = pType.GetProperty("Value");
            if (valueProp != null && valueProp.CanWrite)
            {
                try
                {
                    var converted = CoerceValueForDynamicProperty(valueProp.PropertyType, stringValue);
                    valueProp.SetValue(prop, converted, null);
                    return true;
                }
                catch
                {
                    // 继续尝试 SetValue(EvalVariant)
                }
            }

            var asm = pType.Assembly ?? typeof(BlockReference).Assembly;
            var evalType = FindEvalVariantType(asm);
            if (evalType != null)
            {
                foreach (var ctor in evalType.GetConstructors())
                {
                    var ps = ctor.GetParameters();
                    if (ps.Length != 1 || ps[0].ParameterType != typeof(string)) continue;
                    try
                    {
                        var ev = ctor.Invoke(new object[] { stringValue ?? "" });
                        if (TryInvokeSetValueMethod(prop, pType, ev)) return true;
                    }
                    catch
                    {
                        // try next
                    }
                }

                try
                {
                    var ev2 = Activator.CreateInstance(evalType, stringValue ?? "");
                    if (TryInvokeSetValueMethod(prop, pType, ev2)) return true;
                }
                catch
                {
                    // ignore
                }
            }

            foreach (var m in pType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!string.Equals(m.Name, "SetValue", StringComparison.Ordinal)) continue;
                var ps = m.GetParameters();
                if (ps.Length != 1) continue;
                var pt = ps[0].ParameterType;
                try
                {
                    var arg = CoerceValueForDynamicProperty(pt, stringValue);
                    var ret = m.Invoke(prop, new[] { arg });
                    if (IsErrorStatusFailure(ret)) continue;
                    return true;
                }
                catch
                {
                    // try next overload
                }
            }

            return false;
        }

        private static bool TryInvokeSetValueMethod(object prop, Type pType, object evalVariantInstance)
        {
            if (evalVariantInstance == null) return false;
            var evType = evalVariantInstance.GetType();
            var m = pType.GetMethod("SetValue", BindingFlags.Public | BindingFlags.Instance, null,
                new[] { evType }, null);
            if (m == null) return false;
            try
            {
                var ret = m.Invoke(prop, new[] { evalVariantInstance });
                return !IsErrorStatusFailure(ret);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsErrorStatusFailure(object ret)
        {
            if (ret == null) return false;
            var t = ret.GetType();
            if (!t.IsEnum) return false;
            var name = Enum.GetName(t, ret);
            if (name != null &&
                (string.Equals(name, "eOk", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(name, "OK", StringComparison.OrdinalIgnoreCase)))
                return false;
            try
            {
                var v = Convert.ToInt32(ret);
                return v != 0;
            }
            catch
            {
                return true;
            }
        }

        private static Type FindEvalVariantType(Assembly asm)
        {
            if (asm == null) return null;
            try
            {
                foreach (var t in asm.GetTypes())
                {
                    if (t.Name == "EvalVariant" || t.Name == "GcDbEvalVariant" || t.Name == "DbEvalVariant")
                        return t;
                }
            }
            catch (ReflectionTypeLoadException)
            {
            }
            catch
            {
            }

            return null;
        }

        private static object CoerceValueForDynamicProperty(Type targetType, string s)
        {
            if (targetType == null) return s;
            var t = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (t == typeof(string)) return s ?? "";
            if (t == typeof(double))
            {
                if (double.TryParse(s?.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                    return d;
                if (double.TryParse(s?.Trim(), NumberStyles.Any, CultureInfo.CurrentCulture, out d))
                    return d;
                return 0.0;
            }
            if (t == typeof(float))
            {
                if (float.TryParse(s?.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var f))
                    return f;
                if (float.TryParse(s?.Trim(), NumberStyles.Any, CultureInfo.CurrentCulture, out f))
                    return f;
                return 0f;
            }
            if (t == typeof(int))
            {
                if (int.TryParse(s?.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var i))
                    return i;
                if (int.TryParse(s?.Trim(), NumberStyles.Any, CultureInfo.CurrentCulture, out i))
                    return i;
                return 0;
            }
            if (t == typeof(bool))
            {
                if (bool.TryParse(s?.Trim(), out var b)) return b;
                return false;
            }

            return s;
        }
    }
}
