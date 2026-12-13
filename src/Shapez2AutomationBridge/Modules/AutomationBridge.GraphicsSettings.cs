using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Shapez2AutomationBridge;

internal sealed partial class AutomationBridge
{
    private readonly NativeGraphicsSettingsAdapter graphicsSettings = new NativeGraphicsSettingsAdapter();

    private string GraphicsSettingsCommand(GameSessionOrchestrator session, string id, string op, IReadOnlyDictionary<string,string> command)
    {
        if(op == "graphics_settings_snapshot")
            return BuildResponseJson(id,op,true,"ok",GraphicsJson(graphicsSettings.Snapshot(session,GetBool(command,"capture",true))));
        RequireWriteAllowed(session,command);
        bool minimal=op=="graphics_settings_minimal", restore=op=="graphics_settings_restore";
        return BuildResponseJson(id,op,true,"ok",GraphicsJson(graphicsSettings.Apply(session,
            GetString(command,"snapshotToken",""),GetString(command,"optionId",""),GetString(command,"value",""),minimal,restore)));
    }
    private static string GraphicsJson(object value)
    {
        if(value==null) return "null";
        if(value is bool b) return b?"true":"false";
        if(value is IDictionary dictionary)
        {
            var parts=new List<string>();
            foreach(DictionaryEntry entry in dictionary) parts.Add(GraphicsJson(entry.Key.ToString())+":"+GraphicsJson(entry.Value));
            return "{"+string.Join(",",parts)+"}";
        }
        if(value is string || value.GetType().IsEnum || value is Guid)
        {
            var builder=new StringBuilder(); builder.Append('"');
            foreach(char c in value.ToString())
                if(c=='"'||c=='\\') builder.Append('\\').Append(c);
                else if(c<32) builder.Append("\\u").Append(((int)c).ToString("x4"));
                else builder.Append(c);
            return builder.Append('"').ToString();
        }
        if(value is IEnumerable sequence) return "["+string.Join(",",sequence.Cast<object>().Select(GraphicsJson))+"]";
        return Convert.ToString(value,CultureInfo.InvariantCulture);
    }
}
