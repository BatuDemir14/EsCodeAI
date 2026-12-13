using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EsCode.Application.Interfaces;
using EsCode.Application.Models;
using EsCode.Domain.Entities;
using EsCode.Domain.Enums;

namespace EsCode.Infrastructure.Llm;

internal static class AccExtensions
{
    public static T AlsoAppend<T>(this T acc, string args) where T : class
    {
        var prop = typeof(T).GetProperty("Arguments");
        if (prop?.GetValue(acc) is StringBuilder sb) sb.Append(args);
        return acc;
    }
}
