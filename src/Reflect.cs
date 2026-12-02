using System;
using System.Reflection;

namespace PVZCard.Coop;

public static class Reflect
{
	public static object GetField(object obj, string name)
	{
		if (obj == null)
		{
			return null;
		}
		Type type = obj.GetType();
		while (type != null)
		{
			FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (field != null)
			{
				return field.GetValue(obj);
			}
			type = type.BaseType;
		}
		return null;
	}

	public static void SetField(object obj, string name, object value)
	{
		if (obj == null)
		{
			return;
		}
		Type type = obj.GetType();
		while (type != null)
		{
			FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (field != null)
			{
				field.SetValue(obj, value);
				break;
			}
			type = type.BaseType;
		}
	}

	public static object Call(object obj, string name, params object[] args)
	{
		if (obj == null)
		{
			return null;
		}
		Type type = obj.GetType();
		while (type != null)
		{
			MethodInfo method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (method != null)
			{
				return method.Invoke(obj, args);
			}
			type = type.BaseType;
		}
		return null;
	}
}
