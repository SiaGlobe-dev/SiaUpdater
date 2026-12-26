/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Drawing;

namespace SiaUpdater;

/// <summary>
/// Единая типографика SiaUpdater. Проектные размеры заданы в пикселях при базе
/// 20 px; итоговый размер = design_px × UiScale, где UiScale = Zoom × FontSize/20.
/// GDI+ Font принимает пункты: px × 0.75. Поэтому все окна растут одной
/// пропорцией K, без захардкоженных 9–12 pt «мелких» размеров.
/// </summary>
public static class UiFonts
{
    public static float K => (float)ConfigStore.UiScale;
    public static float Px(double designPxAt20) => (float)Math.Round(designPxAt20 * K, 2);
    public static float Pt(double designPxAt20) => Math.Max(1f, (float)Math.Round(designPxAt20 * K * 0.75, 2));
    public static Font Ui(double designPxAt20, FontStyle style = FontStyle.Regular) => UiKit.UiFont(Pt(designPxAt20), style);
    public static Font Mono(double designPxAt20, FontStyle style = FontStyle.Regular) => UiKit.MonoFont(Pt(designPxAt20), style);
}
