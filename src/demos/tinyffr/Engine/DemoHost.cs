// SPDX-License-Identifier: MIT

using Egodystonic.TinyFFR;
using Egodystonic.TinyFFR.Assets.Text;
using Egodystonic.TinyFFR.Environment;
using Egodystonic.TinyFFR.Environment.Input;
using Egodystonic.TinyFFR.Environment.Local;
using Egodystonic.TinyFFR.Factory.Local;
using Egodystonic.TinyFFR.Rendering;
using Egodystonic.TinyFFR.World;

namespace fennecs.demos.tinyffr.Engine;

/// <summary>
///     Everything the demos share: the TinyFFR factory, the window, the application loop, and a
///     text overlay (a canvas scene composited over whatever the active demo renders).
/// </summary>
public sealed class DemoHost : IDisposable
{
    private const string Keys = "F1 Cubes   F2 N-Body   F3 Battleships   Esc Quit";

    public LocalTinyFfrFactory Factory { get; }
    public Window Window { get; }
    public ApplicationLoop Loop { get; }

    /// <summary>Free-form settings from the command line (--set name=value), read by the demos.</summary>
    public IReadOnlyDictionary<string, string> Options { get; }

    public ILatestKeyboardAndMouseInputRetriever Input => Loop.Input.KeyboardAndMouse;

    private readonly Font _font;
    private readonly FontPen _pen;
    private readonly CanvasScene _canvas;
    private readonly Renderer _hudRenderer;
    private readonly CanvasText _title;
    private readonly CanvasText _info;
    private readonly CanvasText _stats;
    private readonly CanvasText _keys;

    private Renderer? _stageRenderer;
    private Supersampler? _supersampler;
    private RendererCompositor? _compositor;
    private string _lastInfo = "";
    private float _statsTimer;


    public DemoHost(bool vsync, IReadOnlyDictionary<string, string> options)
    {
        Options = options;

        Factory = new LocalTinyFfrFactory(rendererBuilderConfig: new RendererBuilderConfig { EnableVSync = vsync });

        var display = Factory.DisplayDiscoverer.Primary ?? throw new InvalidOperationException("No display connected.");
        Window = Factory.WindowBuilder.CreateWindow(display, size: (1600, 900), title: "fennecs + TinyFFR Demos");
        Loop = Factory.ApplicationLoopBuilder.CreateLoop();

        _font = Factory.AssetLoader.LoadFont(BuiltInFont.SansSerif);
        _pen = _font.CreatePen(BuiltInFontPenStyle.WhiteWithOutline);
        _canvas = Factory.SceneBuilder.CreateCanvasScene();
        _hudRenderer = Factory.RendererBuilder.CreateRenderer(_canvas, Window);

        _title = _canvas.Add(" ", _pen);
        _title.SetPlacementPixels(Orientation2D.Up, (0, 20), 34);

        _info = _canvas.Add(" ", _pen, TextJustification.Left);
        _info.SetPlacementPixels(Orientation2D.UpLeft, (20, 20), 17);

        _stats = _canvas.Add(" ", _pen, TextJustification.Right);
        _stats.SetPlacementPixels(Orientation2D.DownRight, (20, 20), 26);

        _keys = _canvas.Add(Keys, _pen, TextJustification.Left);
        _keys.SetPlacementPixels(Orientation2D.DownLeft, (20, 20), 17);
    }


    /// <summary>
    ///     Starts rendering the given scene underneath the text overlay. <paramref name="flat" /> turns
    ///     off post-processing (tone mapping, bloom), so that sprites show the colors they were drawn in.
    /// </summary>
    public void Present(Scene scene, Camera camera, bool flat = false)
    {
        Unpresent();

        // --set aa=none|fxaa|taa picks the anti-aliasing (TAA if unset); flat scenes are supersampled
        // unless it is none.
        var antiAliasing = Options.GetValueOrDefault("aa", "taa");

        Renderer stage;
        if (!flat)
        {
            stage = Factory.RendererBuilder.CreateRenderer(scene, camera, Window);
            stage.SetQuality(new RenderQualityConfig
            {
                AntiAliasingMode = antiAliasing switch
                {
                    "none" => AntiAliasingMode.None,
                    "fxaa" => AntiAliasingMode.Fxaa,
                    _ => AntiAliasingMode.TaaBalanced,
                },
            });
        }
        else if (antiAliasing == "none")
        {
            stage = Factory.RendererBuilder.CreateRenderer(scene, camera, Window);
            stage.SetQuality(Supersampler.Flat);
        }
        else
        {
            var factor = Options.TryGetValue("supersampling", out var value) ? Math.Clamp(int.Parse(value), 1, 4) : 2;
            _supersampler = new Supersampler(this, scene, camera, factor);
            stage = _supersampler.Output;
        }

        var compositor = Factory.RendererBuilder.CreateCompositor(Window);        compositor.Add(stage, RenderCompositionType.Standard);
        compositor.Add(_hudRenderer, RenderCompositionType.RetainPreviousScenes);

        _stageRenderer = stage;
        _compositor = compositor;
    }


    /// <summary>Stops rendering the current scene, so that its owner can dispose it.</summary>
    public void Unpresent()
    {
        _compositor?.Dispose(false);
        _compositor = null;

        // A supersampler owns its renderers.
        if (_supersampler == null) _stageRenderer?.Dispose();
        _supersampler?.Dispose();
        _supersampler = null;
        _stageRenderer = null;
    }


    /// <summary>Refreshes the overlay from the demo and draws one frame.</summary>
    public void Render(IDemo demo, float dt)
    {
        if (!ReferenceEquals(_lastInfo, demo.Info))
        {
            _lastInfo = demo.Info;
            _title.SetText(demo.Title);
            _info.SetText(WordWrap(demo.Info, 46), TextJustification.Left);
        }

        _statsTimer -= dt;
        if (_statsTimer <= 0f)
        {
            _statsTimer = 0.25f;
            _stats.SetText($"{demo.Stats}\n{MathF.Round(Loop.FramesPerSecondRecentAverage)} fps", TextJustification.Right);
        }

        _supersampler?.Source.Render();
        _compositor?.RenderAll();
    }


    /// <summary>Saves the demo's own render (without the overlay) and the overlay next to it.</summary>
    public void CaptureScreenshot(string path)
    {
        _stageRenderer?.CaptureScreenshot(path);        _hudRenderer.CaptureScreenshot(Path.ChangeExtension(path, ".hud" + Path.GetExtension(path)));
    }


    public void Dispose()
    {
        Unpresent();
        _keys.Dispose();
        _stats.Dispose();
        _info.Dispose();
        _title.Dispose();
        _hudRenderer.Dispose();
        _canvas.Dispose();
        _pen.Dispose();
        _font.Dispose();
        Loop.Dispose();
        Window.Dispose();
        Factory.Dispose();
    }


    private static string WordWrap(string text, int columns)
    {
        var result = new System.Text.StringBuilder(text.Length + 32);
        foreach (var paragraph in text.Split('\n'))
        {
            var column = 0;
            foreach (var word in paragraph.Split(' '))
            {
                if (column > 0 && column + word.Length + 1 > columns)
                {
                    result.Append('\n');
                    column = 0;
                }
                if (column > 0)
                {
                    result.Append(' ');
                    column++;
                }
                result.Append(word);
                column += word.Length;
            }
            result.Append('\n');
        }
        return result.ToString().TrimEnd('\n');
    }
}
