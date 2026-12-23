using System;
using Avalonia.Media.Fonts;

namespace EconomicEvaluation.Client;

public sealed class EconomicEvaluationFontCollection : EmbeddedFontCollection
{
    public EconomicEvaluationFontCollection()
        : base(new Uri("fonts:EconomicEvaluation", UriKind.Absolute),
#if BROWSER
              // 浏览器端嵌入的是子集字体（scripts/subset_web_fonts.py 生成），
              // 以压缩 WASM 首屏下载体积；桌面端使用 Assets/fonts 下的完整字体。
              new Uri("avares://EconomicEvaluation.Client/Assets/webfonts", UriKind.Absolute)
#else
              new Uri("avares://EconomicEvaluation.Client/Assets/fonts", UriKind.Absolute)
#endif
             )
    {
    }
}
