using System;

namespace Shapez2AutomationModGate
{
    internal enum ModGateLanguage
    {
        English,
        SimplifiedChinese,
        TraditionalChinese,
    }

    internal static class ModGateLocalization
    {
        internal static ModGateLanguage ResolveLanguage(string languageCode)
        {
            if (string.IsNullOrWhiteSpace(languageCode))
                return ModGateLanguage.English;

            string normalized = languageCode.Trim().ToLowerInvariant();
            if (normalized.StartsWith("zh-tw", StringComparison.Ordinal) ||
                normalized.StartsWith("zh-hk", StringComparison.Ordinal) ||
                normalized.StartsWith("zh-mo", StringComparison.Ordinal) ||
                normalized.StartsWith("zh-hant", StringComparison.Ordinal) ||
                normalized.Contains("hant"))
            {
                return ModGateLanguage.TraditionalChinese;
            }

            if (normalized.StartsWith("zh", StringComparison.Ordinal))
                return ModGateLanguage.SimplifiedChinese;

            return ModGateLanguage.English;
        }

        internal static string FormatModTitle(
            string baseTitle,
            bool isProtected,
            bool sessionDisabled,
            bool persistedDisabled,
            ModGateLanguage language)
        {
            if (isProtected || (!sessionDisabled && !persistedDisabled))
                return baseTitle;

            if (!sessionDisabled && persistedDisabled)
            {
                return language switch
                {
                    ModGateLanguage.SimplifiedChinese => baseTitle + " [下次重启后禁用]",
                    ModGateLanguage.TraditionalChinese => baseTitle + " [下次重啟後停用]",
                    _ => baseTitle + " [Disable on restart]",
                };
            }

            if (sessionDisabled && persistedDisabled)
            {
                return language switch
                {
                    ModGateLanguage.SimplifiedChinese => baseTitle + " [已禁用]",
                    ModGateLanguage.TraditionalChinese => baseTitle + " [已停用]",
                    _ => baseTitle + " [Disabled]",
                };
            }

            return language switch
            {
                ModGateLanguage.SimplifiedChinese => baseTitle + " [下次重启后启用]",
                ModGateLanguage.TraditionalChinese => baseTitle + " [下次重啟後啟用]",
                _ => baseTitle + " [Enable on restart]",
            };
        }

        internal static string FormatFallbackToggleLabel(
            bool isProtected,
            bool sessionDisabled,
            bool persistedDisabled,
            ModGateLanguage language)
        {
            if (isProtected)
            {
                return language switch
                {
                    ModGateLanguage.SimplifiedChinese => "核心保护",
                    ModGateLanguage.TraditionalChinese => "核心保護",
                    _ => "Core",
                };
            }

            if (!sessionDisabled && !persistedDisabled)
            {
                return language switch
                {
                    ModGateLanguage.SimplifiedChinese => "已启用",
                    ModGateLanguage.TraditionalChinese => "已啟用",
                    _ => "Enabled",
                };
            }

            if (!sessionDisabled && persistedDisabled)
            {
                return language switch
                {
                    ModGateLanguage.SimplifiedChinese => "下次禁用",
                    ModGateLanguage.TraditionalChinese => "重啟停用",
                    _ => "Disable*",
                };
            }

            if (sessionDisabled && persistedDisabled)
            {
                return language switch
                {
                    ModGateLanguage.SimplifiedChinese => "已禁用",
                    ModGateLanguage.TraditionalChinese => "已停用",
                    _ => "Disabled",
                };
            }

            return language switch
            {
                ModGateLanguage.SimplifiedChinese => "下次启用",
                ModGateLanguage.TraditionalChinese => "重啟啟用",
                _ => "Enable*",
            };
        }
    }
}
