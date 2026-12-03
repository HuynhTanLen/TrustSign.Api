using System.Reflection;

namespace TrustSign.Api.Tests;

/// <summary>Đối tượng giả cho interface lớn: chỉ viết các hàm test dùng, hàm còn lại trả giá trị mặc định.</summary>
internal class Stub : DispatchProxy
{
    private Dictionary<string, Func<object?[], object?>> _handlers = [];

    public static T Create<T>(Dictionary<string, Func<object?[], object?>> handlers) where T : class
    {
        T proxy = DispatchProxy.Create<T, Stub>();
        ((Stub)(object)proxy)._handlers = handlers;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (_handlers.TryGetValue(method!.Name, out Func<object?[], object?>? handler))
        {
            return handler(args ?? []);
        }

        Type returnType = method.ReturnType;
        if (returnType == typeof(Task))
        {
            return Task.CompletedTask;
        }

        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            Type inner = returnType.GetGenericArguments()[0];
            object? value = inner.IsValueType ? Activator.CreateInstance(inner) : null;
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, [value]);
        }

        return returnType.IsValueType && returnType != typeof(void) ? Activator.CreateInstance(returnType) : null;
    }
}
