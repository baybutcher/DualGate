using DS4Windows;
using DualGate.Controls;
using DualGate.Services;

namespace DualGate.Views;

/// <summary>Настройки Audio Haptics. Одни и те же в редакторе профиля и в карточке контроллера.</summary>
public static class HapticsRows
{
    public static void Add(Form form, Func<HapticsSettings> model, Func<bool> dualSense)
    {
        form.Note(Loc.Get("Ui.HxGameHapticsTip")).Toggle("Ui.HxGameHaptics", nameof(HapticsSettings.GameHaptics));
        form.Slider("Ui.HxStrength", nameof(HapticsSettings.GameGain), 0, 200, 5, () => model().GameHaptics);
        form.Note(Loc.Get("Ui.HxSmoothTip")).Toggle("Ui.HxSmooth", nameof(HapticsSettings.SmoothRumble), dualSense);
        form.Slider("Ui.HxSmoothStrength", nameof(HapticsSettings.SmoothRumbleStrength), 0, 200, 5, () => dualSense() && model().SmoothRumble);
        Sound(form, model);
    }

    private static void Sound(Form form, Func<HapticsSettings> model)
    {
        bool On() => model().UseSound;
        Func<bool> When(params SoundStyle[] styles) => () => On() && styles.Contains(model().SoundStyle);

        form.Note(Loc.Get("Ui.HxSoundNote")).Toggle("Ui.HxSound", nameof(HapticsSettings.UseSound));
        form.Choice("Ui.HxStyle", nameof(HapticsSettings.SoundStyle),
        [
            (Loc.Get("Ui.HxTone"), SoundStyle.Tone),
            (Loc.Get("Ui.HxHitsOnly"), SoundStyle.Hits),
            (Loc.Get("Ui.HxFullRange"), SoundStyle.Full),
            (Loc.Get("Ui.HxBass"), SoundStyle.Bass),
        ], On);
        form.Choice("Ui.HxSource", nameof(HapticsSettings.SoundSource),
        [
            (Loc.Get("Ui.HxAllSound"), SoundSource.System),
            (Loc.Get("Ui.HxForeground"), SoundSource.Foreground),
            (Loc.Get("Ui.HxFullScreen"), SoundSource.FullScreen),
        ], On);
        form.Choice("Ui.HxMix", nameof(HapticsSettings.SoundMix),
        [
            (Loc.Get("Ui.HxWhenSilent"), SoundMix.WhenGameSilent),
            (Loc.Get("Ui.HxTogether"), SoundMix.Mix),
            (Loc.Get("Ui.HxReplace"), SoundMix.Replace),
        ], On);

        form.Slider("Ui.HxStrength", nameof(HapticsSettings.SoundGain), 0, 200, 5, On);
        form.Slider("Ui.HxCutoff", nameof(HapticsSettings.SoundCutoff), 30, 400, 10, When(SoundStyle.Bass, SoundStyle.Tone, SoundStyle.Hits));
        form.Slider("Ui.HxResponse", nameof(HapticsSettings.SoundPunch), 0, 200, 5, When(SoundStyle.Bass));
        form.Note(Loc.Get("Ui.HxSmoothnessNote")).Slider("Ui.HxSmoothness", nameof(HapticsSettings.SoundSmoothness), 20, 400, 10, When(SoundStyle.Tone, SoundStyle.Hits));
        form.Slider("Ui.HxGate", nameof(HapticsSettings.SoundGate), 0, 30, 1, On);
    }
}
