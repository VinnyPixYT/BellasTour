using System;
using System.Collections.Generic;
using System.Reflection;

namespace BellasTour.Util
{
    internal static class ReflectionHelper
    {
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Dictionary<string, FieldInfo> FieldCache = new Dictionary<string, FieldInfo>();
        private static readonly Dictionary<string, MethodInfo> MethodCache = new Dictionary<string, MethodInfo>();

        public static T GetField<T>(object instance, string fieldName)
        {
            if (instance == null)
            {
                return default;
            }

            FieldInfo field = FindField(instance.GetType(), fieldName);
            if (field == null)
            {
                return default;
            }

            object value = field.GetValue(instance);
            return value is T typed ? typed : default;
        }

        public static void SetField(object instance, string fieldName, object value)
        {
            if (instance == null)
            {
                return;
            }

            FieldInfo field = FindField(instance.GetType(), fieldName);
            field?.SetValue(instance, value);
        }

        public static object InvokePrivateMethod(object instance, string methodName, params object[] args)
        {
            if (instance == null)
            {
                return null;
            }

            MethodInfo method = FindMethod(instance.GetType(), methodName);
            return method?.Invoke(instance, args);
        }

        private static FieldInfo FindField(Type type, string name)
        {
            string key = type.FullName + ":" + name;
            if (FieldCache.TryGetValue(key, out FieldInfo cached))
            {
                return cached;
            }

            FieldInfo field = null;
            for (Type current = type; current != null && field == null; current = current.BaseType)
            {
                field = current.GetField(name, InstanceFlags | BindingFlags.DeclaredOnly);
            }

            FieldCache[key] = field;
            return field;
        }

        private static MethodInfo FindMethod(Type type, string name)
        {
            string key = type.FullName + ":" + name;
            if (MethodCache.TryGetValue(key, out MethodInfo cached))
            {
                return cached;
            }

            MethodInfo method = null;
            for (Type current = type; current != null && method == null; current = current.BaseType)
            {
                method = current.GetMethod(name, InstanceFlags | BindingFlags.DeclaredOnly);
            }

            MethodCache[key] = method;
            return method;
        }
    }
}
