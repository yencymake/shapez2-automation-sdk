using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Core.Localization;
using Game.Core.Modding;
using MonoMod.RuntimeDetour;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ILogger = Core.Logging.ILogger;

namespace Shapez2AutomationModGate
{
    internal sealed class ModGateMenuUi : IDisposable
    {
        private const string NativeToggleObjectName = "ModGateToggleControl";
        private const string FallbackToggleObjectName = "ModGateToggleButton";

        private delegate void ConstructOriginal(
            HUDModMenuEntry self,
            IModDescriptor descriptor,
            ModManifest manifest,
            IDictionary<IModId, IModDescriptor> allMods);

        private delegate void ConstructDetour(
            ConstructOriginal original,
            HUDModMenuEntry self,
            IModDescriptor descriptor,
            ModManifest manifest,
            IDictionary<IModId, IModDescriptor> allMods);

        private static readonly BindingFlags AnyInstance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly FieldInfo UiModTitleField =
            typeof(HUDModMenuEntry).GetField("UIModTitle", AnyInstance);

        private static readonly FieldInfo UiExploreDirectoryButtonField =
            typeof(HUDModMenuEntry).GetField("UIExploreDirectoryButton", AnyInstance);

        private static readonly FieldInfo UiSteamPageButtonField =
            typeof(HUDModMenuEntry).GetField("UISteamPageButton", AnyInstance);

        private static readonly FieldInfo UiOpenSourceButtonField =
            typeof(HUDModMenuEntry).GetField("UIOpenSourceButton", AnyInstance);

        private static readonly MethodInfo SetModTitleStringMethod =
            typeof(HUDModMenuEntry).GetMethod(
                "SetModTitle",
                AnyInstance,
                null,
                new[] { typeof(string) },
                null);

        private static readonly FieldInfo HudLocalizedTextUiTextField =
            typeof(HUDLocalizedText).GetField("UIText", AnyInstance);

        private static readonly FieldInfo HudLocalizedTextResolverField =
            typeof(HUDLocalizedText).GetField("Resolver", AnyInstance);

        private static readonly FieldInfo HudIconButtonIconField =
            typeof(HUDIconButton).GetField("UIIcon", AnyInstance);

        private static readonly FieldInfo HudIconButtonSoundPlayerField =
            typeof(HUDIconButton).GetField("UISoundPlayer", AnyInstance);

        private static readonly FieldInfo HudToggleButtonField =
            typeof(HUDToggleControl).GetField("UIButton", AnyInstance);

        private static readonly FieldInfo HudToggleKnobField =
            typeof(HUDToggleControl).GetField("UIKnobTransform", AnyInstance);

        private static readonly FieldInfo HudToggleSoundPlayerField =
            typeof(HUDToggleControl).GetField("UISoundPlayer", AnyInstance);

        private static readonly MethodInfo HudToggleConstructMethod =
            typeof(HUDToggleControl).GetMethod("Construct", AnyInstance);

        private static readonly object InstanceLock = new object();
        private static ModGateMenuUi activeInstance;

        private readonly ILogger logger;
        private readonly string configPath;
        private readonly HashSet<string> sessionDisabledSet;
        private HashSet<string> persistedDisabledSet;
        private readonly Hook constructHook;
        private readonly ConditionalWeakTable<HUDToggleControl, ActionHolder> nativeBindings =
            new ConditionalWeakTable<HUDToggleControl, ActionHolder>();
        private bool loggedUiMode;
        private bool disposed;

        private sealed class ActionHolder
        {
            public Action Handler;
            public bool SuppressEvents;
        }

        internal ModGateMenuUi(
            ILogger logger,
            string configPath,
            HashSet<string> sessionDisabledSet,
            HashSet<string> persistedDisabledSet)
        {
            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
            this.configPath = configPath ?? throw new ArgumentNullException(nameof(configPath));
            this.sessionDisabledSet = sessionDisabledSet ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            this.persistedDisabledSet = persistedDisabledSet ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            MethodInfo target = typeof(HUDModMenuEntry).GetMethod(
                "Construct",
                AnyInstance,
                null,
                new[]
                {
                    typeof(IModDescriptor),
                    typeof(ModManifest),
                    typeof(IDictionary<IModId, IModDescriptor>)
                },
                null);

            if (target == null)
            {
                logger.Warning?.Log("Shapez2AutomationModGate: HUDModMenuEntry.Construct not found; mod manager toggle UI disabled.");
                return;
            }

            MethodInfo detour = typeof(ModGateMenuUi).GetMethod(
                nameof(Detour_Construct),
                BindingFlags.Static | BindingFlags.NonPublic);

            lock (InstanceLock)
            {
                activeInstance = this;
                constructHook = new Hook(target, detour);
            }

            logger.Info?.Log("Shapez2AutomationModGate: mod manager UI toggle hook installed");
        }

        private static void Detour_Construct(
            ConstructOriginal original,
            HUDModMenuEntry self,
            IModDescriptor descriptor,
            ModManifest manifest,
            IDictionary<IModId, IModDescriptor> allMods)
        {
            original(self, descriptor, manifest, allMods);

            ModGateMenuUi current = activeInstance;
            if (current == null || current.disposed || self == null || descriptor == null)
                return;

            try
            {
                current.AttachOrRefreshToggle(self, descriptor);
            }
            catch (Exception ex)
            {
                current.logger.Warning?.Log($"Shapez2AutomationModGate: failed to attach toggle UI: {ex}");
            }
        }

        private void AttachOrRefreshToggle(HUDModMenuEntry entry, IModDescriptor descriptor)
        {
            string rawId = descriptor.ModId?.ToString() ?? string.Empty;
            string typeName = descriptor.ModId?.GetType().Name ?? string.Empty;
            string canonicalId = ModGatePolicy.BuildCanonicalId(typeName, rawId);
            string baseTitle = descriptor.ModTitle ?? rawId;

            if (string.IsNullOrWhiteSpace(canonicalId))
                return;

            HUDIconButton exploreBtn = UiExploreDirectoryButtonField?.GetValue(entry) as HUDIconButton;
            HUDIconButton steamBtn = UiSteamPageButtonField?.GetValue(entry) as HUDIconButton;
            HUDIconButton sourceBtn = UiOpenSourceButtonField?.GetValue(entry) as HUDIconButton;

            Transform buttonParent =
                exploreBtn?.transform.parent ??
                steamBtn?.transform.parent ??
                sourceBtn?.transform.parent ??
                entry.transform;

            if (buttonParent == null)
                return;

            bool isProtected = ModGatePolicy.IsProtectedMod(canonicalId, rawId, baseTitle);
            bool sessionDisabled = !isProtected &&
                ModGatePolicy.IsDisabled(sessionDisabledSet, canonicalId, rawId, baseTitle);
            ModGateLanguage language = DetectLanguage(entry);

            HUDIconButton referenceIconButton = exploreBtn ?? steamBtn ?? sourceBtn;
            HUDToggleControl nativeToggle = EnsureNativeToggleControl(buttonParent, referenceIconButton);

            if (nativeToggle != null)
            {
                RemoveChildIfPresent(buttonParent, FallbackToggleObjectName);
                LogAttachModeOnce("native HUDToggleControl", language);
                AttachNativeToggle(entry, nativeToggle, canonicalId, rawId, baseTitle, isProtected, sessionDisabled, language);
            }
            else
            {
                LogAttachModeOnce("fallback sliced button", language);
                AttachFallbackToggle(entry, buttonParent, referenceIconButton, canonicalId, rawId, baseTitle, isProtected, sessionDisabled, language);
            }

            if (buttonParent is RectTransform parentRect)
                LayoutRebuilder.ForceRebuildLayoutImmediate(parentRect);
        }

        private void AttachNativeToggle(
            HUDModMenuEntry entry,
            HUDToggleControl nativeToggle,
            string canonicalId,
            string rawId,
            string baseTitle,
            bool isProtected,
            bool sessionDisabled,
            ModGateLanguage language)
        {
            ActionHolder holder = nativeBindings.GetOrCreateValue(nativeToggle);
            if (holder.Handler != null)
            {
                nativeToggle.OnChanged.Unregister(holder.Handler);
                holder.Handler = null;
            }

            void RefreshVisual()
            {
                bool persistedDisabled = ReadPersistedDisabled(isProtected, canonicalId, rawId, baseTitle);
                holder.SuppressEvents = true;
                try
                {
                    nativeToggle.SetValueInstantSilent(!persistedDisabled);
                    nativeToggle.Interactable = !isProtected;
                }
                finally
                {
                    holder.SuppressEvents = false;
                }

                string titleText = ModGateLocalization.FormatModTitle(
                    baseTitle,
                    isProtected,
                    sessionDisabled,
                    persistedDisabled,
                    language);
                SetModTitleStringMethod?.Invoke(entry, new object[] { titleText });
            }

            if (!isProtected)
            {
                holder.Handler = () =>
                {
                    if (holder.SuppressEvents)
                        return;

                    try
                    {
                        ToggleModInConfig(canonicalId, rawId, baseTitle);
                        RefreshVisual();
                    }
                    catch (Exception ex)
                    {
                        logger.Warning?.Log($"Shapez2AutomationModGate: native toggle failed for {canonicalId}: {ex}");
                        RefreshVisual();
                    }
                };
                nativeToggle.OnChanged.Register(holder.Handler);
            }

            RefreshVisual();
        }

        private void AttachFallbackToggle(
            HUDModMenuEntry entry,
            Transform buttonParent,
            HUDIconButton referenceIconButton,
            string canonicalId,
            string rawId,
            string baseTitle,
            bool isProtected,
            bool sessionDisabled,
            ModGateLanguage language)
        {
            (Button button, Image background, TextMeshProUGUI label) =
                EnsureFallbackButton(entry, buttonParent, referenceIconButton);

            void RefreshVisual()
            {
                bool persistedDisabled = ReadPersistedDisabled(isProtected, canonicalId, rawId, baseTitle);
                ApplyFallbackVisualState(entry, button, background, label, baseTitle, isProtected, sessionDisabled, persistedDisabled, language);
            }

            button.onClick.RemoveAllListeners();
            if (!isProtected)
            {
                button.onClick.AddListener(() =>
                {
                    try
                    {
                        ToggleModInConfig(canonicalId, rawId, baseTitle);
                        RefreshVisual();
                    }
                    catch (Exception ex)
                    {
                        logger.Warning?.Log($"Shapez2AutomationModGate: fallback toggle failed for {canonicalId}: {ex}");
                    }
                });
            }

            RefreshVisual();
        }

        private bool ReadPersistedDisabled(bool isProtected, string canonicalId, string rawId, string baseTitle)
        {
            if (isProtected)
                return false;

            lock (InstanceLock)
            {
                return ModGatePolicy.IsDisabled(persistedDisabledSet, canonicalId, rawId, baseTitle);
            }
        }

        private static ModGateLanguage DetectLanguage(HUDModMenuEntry entry)
        {
            try
            {
                HUDLocalizedText titleComponent = UiModTitleField?.GetValue(entry) as HUDLocalizedText;
                if (titleComponent != null)
                {
                    ILocalizationResolver resolver = HudLocalizedTextResolverField?.GetValue(titleComponent) as ILocalizationResolver;
                    string dbCode = resolver?.Database?.LanguageCode;
                    if (!string.IsNullOrWhiteSpace(dbCode))
                        return ModGateLocalization.ResolveLanguage(dbCode);

                    string cultureName = resolver?.Culture?.Name;
                    if (!string.IsNullOrWhiteSpace(cultureName))
                        return ModGateLocalization.ResolveLanguage(cultureName);
                }
            }
            catch
            {
                // Fall back to system/runtime culture below if game localization objects differ.
            }

            string uiCulture = CultureInfo.CurrentUICulture?.Name;
            if (!string.IsNullOrWhiteSpace(uiCulture) &&
                uiCulture.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                return ModGateLocalization.ResolveLanguage(uiCulture);
            }

            return Application.systemLanguage switch
            {
                SystemLanguage.ChineseTraditional => ModGateLanguage.TraditionalChinese,
                SystemLanguage.ChineseSimplified or SystemLanguage.Chinese => ModGateLanguage.SimplifiedChinese,
                _ => ModGateLanguage.English,
            };
        }

        private void LogAttachModeOnce(string mode, ModGateLanguage language)
        {
            if (loggedUiMode)
                return;

            loggedUiMode = true;
            logger.Info?.Log($"Shapez2AutomationModGate: attached mod manager toggle via {mode} (language={language})");
        }

        private static void RemoveChildIfPresent(Transform parent, string childName)
        {
            Transform existing = parent.Find(childName);
            if (existing != null)
                UnityEngine.Object.Destroy(existing.gameObject);
        }

        private HUDToggleControl EnsureNativeToggleControl(Transform buttonParent, HUDIconButton referenceIconButton)
        {
            Transform existing = buttonParent.Find(NativeToggleObjectName);
            if (existing != null)
            {
                HUDToggleControl existingControl = existing.GetComponent<HUDToggleControl>();
                if (existingControl != null)
                {
                    EnsureNativeToggleLayout(existingControl, referenceIconButton);
                    return existingControl;
                }
            }

            HUDToggleControl template = FindNativeToggleTemplate();
            if (template == null)
                return null;

            HUDToggleControl clone = UnityEngine.Object.Instantiate(template, buttonParent, false);
            clone.name = NativeToggleObjectName;
            clone.transform.SetAsFirstSibling();
            clone.gameObject.SetActive(true);

            EnsureNativeToggleLayout(clone, referenceIconButton, template);

            Button internalButton = HudToggleButtonField?.GetValue(clone) as Button;
            internalButton?.onClick.RemoveAllListeners();

            object soundPlayer =
                HudToggleSoundPlayerField?.GetValue(template) ??
                (referenceIconButton != null ? HudIconButtonSoundPlayerField?.GetValue(referenceIconButton) : null);

            if (HudToggleConstructMethod != null)
            {
                HudToggleConstructMethod.Invoke(clone, new[] { soundPlayer });
            }

            return clone;
        }

        private static HUDToggleControl FindNativeToggleTemplate()
        {
            HUDToggleControl[] candidates = Resources.FindObjectsOfTypeAll<HUDToggleControl>();
            for (int i = 0; i < candidates.Length; i++)
            {
                HUDToggleControl candidate = candidates[i];
                if (candidate == null || candidate.gameObject == null)
                    continue;
                if (string.Equals(candidate.name, NativeToggleObjectName, StringComparison.Ordinal))
                    continue;
                if (HudToggleButtonField?.GetValue(candidate) == null || HudToggleKnobField?.GetValue(candidate) == null)
                    continue;
                return candidate;
            }

            return null;
        }

        private static void EnsureNativeToggleLayout(
            HUDToggleControl control,
            HUDIconButton referenceIconButton,
            HUDToggleControl template = null)
        {
            float width = 76f;
            float height = 38f;

            RectTransform templateRect = (template != null ? template.transform : control.transform) as RectTransform;
            if (templateRect != null)
            {
                if (templateRect.rect.width > 10f)
                    width = templateRect.rect.width;
                else if (templateRect.sizeDelta.x > 10f)
                    width = templateRect.sizeDelta.x;

                if (templateRect.rect.height > 10f)
                    height = templateRect.rect.height;
                else if (templateRect.sizeDelta.y > 10f)
                    height = templateRect.sizeDelta.y;
            }

            if (referenceIconButton != null && referenceIconButton.transform is RectTransform iconRect)
            {
                float iconHeight = iconRect.rect.height > 10f ? iconRect.rect.height : iconRect.sizeDelta.y;
                if (iconHeight > 10f)
                    height = Math.Min(height, iconHeight);
            }

            LayoutElement layout = control.GetComponent<LayoutElement>() ?? control.gameObject.AddComponent<LayoutElement>();
            layout.minWidth = width;
            layout.preferredWidth = width;
            layout.minHeight = height;
            layout.preferredHeight = height;
            layout.flexibleWidth = 0f;
            layout.flexibleHeight = 0f;
        }

        private void ToggleModInConfig(string canonicalId, string rawId, string baseTitle)
        {
            lock (InstanceLock)
            {
                string[] existingLines = File.Exists(configPath)
                    ? File.ReadAllLines(configPath)
                    : Array.Empty<string>();

                HashSet<string> currentFileSet = ModGatePolicy.BuildDisabledSet(existingLines, null);
                bool currentlyDisabled = ModGatePolicy.IsDisabled(currentFileSet, canonicalId, rawId, baseTitle);
                bool targetDisabled = !currentlyDisabled;

                string[] updatedLines = ModGatePolicy.UpdateDisabledFileLines(
                    existingLines,
                    canonicalId,
                    rawId,
                    baseTitle,
                    targetDisabled);

                ModGatePolicy.WriteDisabledFileAtomically(configPath, updatedLines);
                persistedDisabledSet = ModGatePolicy.BuildDisabledSet(updatedLines, null);

                logger.Info?.Log(
                    $"Shapez2AutomationModGate: UI toggled {canonicalId} ({baseTitle}) -> {(targetDisabled ? "disabled" : "enabled")} (takes effect after restart)");
            }
        }

        private static (Button Button, Image Background, TextMeshProUGUI Label) EnsureFallbackButton(
            HUDModMenuEntry entry,
            Transform buttonParent,
            HUDIconButton referenceIconButton)
        {
            Transform existing = buttonParent.Find(FallbackToggleObjectName);
            GameObject buttonObj;
            if (existing != null)
            {
                buttonObj = existing.gameObject;
            }
            else
            {
                buttonObj = new GameObject(
                    FallbackToggleObjectName,
                    typeof(RectTransform),
                    typeof(CanvasRenderer),
                    typeof(Image),
                    typeof(Button),
                    typeof(LayoutElement));
                buttonObj.transform.SetParent(buttonParent, false);
                buttonObj.transform.SetAsFirstSibling();
            }

            LayoutElement layout = buttonObj.GetComponent<LayoutElement>() ?? buttonObj.AddComponent<LayoutElement>();
            layout.minWidth = 88f;
            layout.preferredWidth = 96f;
            layout.minHeight = 36f;
            layout.preferredHeight = 40f;
            layout.flexibleWidth = 0f;

            Image background = buttonObj.GetComponent<Image>() ?? buttonObj.AddComponent<Image>();
            Image slicedRef = FindSlicedBackgroundSprite(referenceIconButton);
            if (slicedRef != null)
            {
                background.sprite = slicedRef.sprite;
                background.type = Image.Type.Sliced;
            }

            Button button = buttonObj.GetComponent<Button>() ?? buttonObj.AddComponent<Button>();
            button.targetGraphic = background;
            button.transition = Selectable.Transition.ColorTint;
            button.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f),
                pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f),
                selectedColor = Color.white,
                disabledColor = new Color(0.75f, 0.75f, 0.75f, 0.85f),
                colorMultiplier = 1f,
                fadeDuration = 0.08f
            };

            Transform labelTransform = buttonObj.transform.Find("Label");
            GameObject labelObj;
            if (labelTransform != null)
            {
                labelObj = labelTransform.gameObject;
            }
            else
            {
                labelObj = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                labelObj.transform.SetParent(buttonObj.transform, false);
            }

            RectTransform labelRect = labelObj.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(6f, 2f);
            labelRect.offsetMax = new Vector2(-6f, -2f);

            TextMeshProUGUI label = labelObj.GetComponent<TextMeshProUGUI>() ?? labelObj.AddComponent<TextMeshProUGUI>();
            label.raycastTarget = false;
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = 15f;
            label.color = Color.white;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;

            CopyFontFromTitle(entry, label);
            return (button, background, label);
        }

        private static Image FindSlicedBackgroundSprite(HUDIconButton referenceButton)
        {
            if (referenceButton == null)
                return null;

            Image iconImg = HudIconButtonIconField?.GetValue(referenceButton) as Image;
            Image[] images = referenceButton.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
            {
                Image img = images[i];
                if (img == null || ReferenceEquals(img, iconImg) || img.sprite == null)
                    continue;
                if (img.type == Image.Type.Sliced)
                    return img;
            }

            return null;
        }

        private static void CopyFontFromTitle(HUDModMenuEntry entry, TextMeshProUGUI targetLabel)
        {
            HUDLocalizedText titleComponent = UiModTitleField?.GetValue(entry) as HUDLocalizedText;
            if (titleComponent == null)
                return;

            TMP_Text sourceTmp = HudLocalizedTextUiTextField?.GetValue(titleComponent) as TMP_Text;
            if (sourceTmp == null)
                return;

            if (sourceTmp.font != null)
                targetLabel.font = sourceTmp.font;
            if (sourceTmp.fontSharedMaterial != null)
                targetLabel.fontSharedMaterial = sourceTmp.fontSharedMaterial;
        }

        private static void ApplyFallbackVisualState(
            HUDModMenuEntry entry,
            Button button,
            Image background,
            TextMeshProUGUI label,
            string baseTitle,
            bool isProtected,
            bool sessionDisabled,
            bool persistedDisabled,
            ModGateLanguage language)
        {
            button.interactable = !isProtected;
            label.text = ModGateLocalization.FormatFallbackToggleLabel(isProtected, sessionDisabled, persistedDisabled, language);
            background.color = isProtected
                ? new Color(0.22f, 0.26f, 0.32f, 0.72f)
                : persistedDisabled
                    ? new Color(0.32f, 0.24f, 0.26f, 0.90f)
                    : new Color(0.19f, 0.28f, 0.34f, 0.92f);

            string titleText = ModGateLocalization.FormatModTitle(baseTitle, isProtected, sessionDisabled, persistedDisabled, language);
            SetModTitleStringMethod?.Invoke(entry, new object[] { titleText });
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            lock (InstanceLock)
            {
                if (ReferenceEquals(activeInstance, this))
                    activeInstance = null;
                constructHook?.Dispose();
            }
        }
    }
}
