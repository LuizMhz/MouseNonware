using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseNonware.Engine;
using MouseNonware.Storage.Catalog;

namespace MouseNonware.App.ViewModels;

/// <summary>Uma área clicável do desenho (em coordenadas da imagem do mouse).</summary>
public sealed record StageRegion(ButtonSlotViewModel Slot, Geometry Geometry);

/// <summary>
/// Botão que existe no mouse mas não é configurável aqui (ex.: laterais do lado direito de um
/// mouse ambidestro): aparece apagado, com uma dica.
/// </summary>
public sealed record StageFixedPart(Geometry Geometry, string ToolTip);

/// <summary>Legenda de um botão: posição da caixa, linha até o botão e o ponto no botão.</summary>
public sealed record StageCallout(ButtonSlotViewModel Slot, double Left, double Top, PointCollection Connector, double DotLeft, double DotTop);

/// <summary>
/// O "palco" da tela Botões (Fase 6): a imagem do mouse vista de cima, com as áreas clicáveis,
/// as legendas e as linhas, montado conforme a FAMÍLIA do mouse.
/// </summary>
/// <remarks>
/// <para><b>Coordenadas.</b> As áreas são medidas na imagem aprovada (674 × 1265 px, ver a nota
/// "Fase 6 - Plano"). A imagem entra no palco de 880 × 470 reduzida a <see cref="Scale"/> na posição
/// (<see cref="ImageLeft"/>, <see cref="ImageTop"/>); por isso as áreas, desenhadas DENTRO da mesma
/// transformação, sempre ficam em cima do botão certo.</para>
/// <para><b>Canhoto</b>: a imagem e as áreas são espelhadas (os botões laterais vão para a direita) e as
/// legendas das laterais trocam de lado. <b>Ambidestro</b>: as laterais do lado direito aparecem
/// apagadas. Famílias ainda sem imagem própria usam a do simétrico e avisam ("desenho provisório").</para>
/// </remarks>
public sealed class MouseStage
{
    public const double ImageWidth = 674;
    public const double ImageHeight = 1265;
    public const double Scale = 0.348;
    public const double ImageLeft = 323;
    public const double ImageTop = 14;

    private const double CalloutWidth = 210;
    private const double CalloutHalfHeight = 28;
    private const double RightColumn = 670;

    // Medidas na imagem do simétrico (px da imagem recortada).
    private const string LeftZone = "M336,16 C252,16 178,32 128,64 C104,82 88,106 78,138 L80,320 L88,515 C91,540 104,553 135,556 L336,557 Z";
    private const string RightZone = "M336,16 C420,16 494,32 544,64 C568,82 584,106 594,138 L592,320 L584,515 C581,540 568,553 537,556 L336,557 Z";
    private const string WheelUpZone = "M300,186 C300,166 316,150 336,150 C356,150 372,166 372,186 L372,218 L300,218 Z";
    private const string MiddleZone = "M300,218 L372,218 L372,294 L300,294 Z";
    private const string WheelDownZone = "M300,294 L372,294 L372,326 C372,346 356,362 336,362 C316,362 300,346 300,326 Z";
    private const string WheelLeftZone = "M284,236 L266,256 L284,276 Z";
    private const string WheelRightZone = "M388,236 L406,256 L388,276 Z";
    private const string FrontSideZone = "M24,392 C24,382 32,378 40,380 C47,382 50,392 50,400 L50,522 C50,534 44,541 36,540 C28,538 25,530 25,520 Z";
    private const string BackSideZone = "M29,562 C29,552 36,548 43,550 C50,552 55,560 55,568 L55,734 C55,744 49,750 41,748 C33,746 30,740 30,730 Z";

    private static readonly Dictionary<string, ImageSource?> s_images = [];

    private MouseStage(MouseFamily family, bool flip, ImageSource? image, bool isPlaceholder)
    {
        Family = family;
        Flip = flip;
        Image = image;
        IsPlaceholder = isPlaceholder;
        var transform = new TransformGroup();
        if (flip)
        {
            transform.Children.Add(new ScaleTransform(-1, 1, ImageWidth / 2, 0));
        }

        transform.Children.Add(new ScaleTransform(Scale, Scale));
        transform.Freeze();
        ImageTransform = transform;
    }

    public MouseFamily Family { get; }

    /// <summary>Imagem espelhada (canhoto).</summary>
    public bool Flip { get; }

    /// <summary>A imagem do mouse (nula se o recurso não carregar; o palco fica só com as áreas).</summary>
    public ImageSource? Image { get; }

    /// <summary>A família ainda não tem imagem própria: usa a do simétrico.</summary>
    public bool IsPlaceholder { get; }

    public string PlaceholderText => IsPlaceholder
        ? $"Desenho provisório: a imagem do formato {FamilyName(Family)} ainda não foi feita. Os botões funcionam do mesmo jeito."
        : "";

    public Transform ImageTransform { get; }

    public IReadOnlyList<StageRegion> Regions { get; private init; } = [];

    public IReadOnlyList<StageFixedPart> FixedParts { get; private init; } = [];

    public IReadOnlyList<StageCallout> Callouts { get; private init; } = [];

    public static string FamilyName(MouseFamily family) => family switch
    {
        MouseFamily.ErgonomicRight => "ergonômico",
        MouseFamily.ErgonomicLeft => "ergonômico canhoto",
        MouseFamily.Ambidextrous => "ambidestro",
        MouseFamily.Compact => "compacto",
        _ => "simétrico",
    };

    /// <summary>Monta o palco da família, com as legendas dos botões de <paramref name="slot"/>.</summary>
    /// <param name="showExtra">Mostrar a roda para os lados (inclinação).</param>
    public static MouseStage Build(MouseFamily family, Func<MouseButton, ButtonSlotViewModel> slot, bool showExtra)
    {
        bool flip = family == MouseFamily.ErgonomicLeft;
        (ImageSource? image, bool placeholder) = LoadImage(family);

        var regions = new List<StageRegion>
        {
            // No canhoto a imagem é espelhada: a metade DIREITA da imagem aparece à esquerda na tela.
            new(slot(MouseButton.Left), Parse(flip ? RightZone : LeftZone)),
            new(slot(MouseButton.Right), Parse(flip ? LeftZone : RightZone)),
            new(slot(MouseButton.WheelUp), Parse(WheelUpZone)),
            new(slot(MouseButton.Middle), Parse(MiddleZone)),
            new(slot(MouseButton.WheelDown), Parse(WheelDownZone)),
            new(slot(MouseButton.XButton2), Parse(FrontSideZone)),
            new(slot(MouseButton.XButton1), Parse(BackSideZone)),
        };
        if (showExtra)
        {
            regions.Add(new(slot(MouseButton.WheelLeft), Parse(flip ? WheelRightZone : WheelLeftZone)));
            regions.Add(new(slot(MouseButton.WheelRight), Parse(flip ? WheelLeftZone : WheelRightZone)));
        }

        // As áreas ficam dentro da transformação da imagem: no canhoto, a imagem (e as áreas) são
        // espelhadas; esquerdo/direito e a inclinação são trocados acima para continuarem no lugar certo.
        List<StageFixedPart> fixedParts = family == MouseFamily.Ambidextrous
            ? [new(Mirror(FrontSideZone), RightSideTip), new(Mirror(BackSideZone), RightSideTip)]
            : [];

        // Pontos de cada botão na imagem (antes de espelhar).
        var anchors = new Dictionary<MouseButton, Point>
        {
            [MouseButton.Left] = new(190, 330),
            [MouseButton.Right] = new(486, 330),
            [MouseButton.XButton2] = new(38, 460),
            [MouseButton.XButton1] = new(42, 650),
            [MouseButton.WheelUp] = new(336, 182),
            [MouseButton.Middle] = new(336, 256),
            [MouseButton.WheelDown] = new(336, 332),
            [MouseButton.WheelLeft] = new(276, 256),
            [MouseButton.WheelRight] = new(396, 256),
        };
        if (flip)
        {
            (anchors[MouseButton.Left], anchors[MouseButton.Right]) = (anchors[MouseButton.Right], anchors[MouseButton.Left]);
            (anchors[MouseButton.WheelLeft], anchors[MouseButton.WheelRight]) = (anchors[MouseButton.WheelRight], anchors[MouseButton.WheelLeft]);
        }

        // Coluna (esquerda = 0, direita = 670) e altura de cada legenda.
        List<(MouseButton Button, bool RightSide, double Top)> places = flip
            ?
            [
                (MouseButton.Left, false, 30), (MouseButton.WheelUp, false, 120), (MouseButton.Middle, false, 210), (MouseButton.WheelDown, false, 300),
                (MouseButton.Right, true, 50), (MouseButton.XButton2, true, 190), (MouseButton.XButton1, true, 300),
                (MouseButton.WheelLeft, false, 400), (MouseButton.WheelRight, true, 120),
            ]
            :
            [
                (MouseButton.Left, false, 50), (MouseButton.XButton2, false, 190), (MouseButton.XButton1, false, 300),
                (MouseButton.Right, true, 30), (MouseButton.WheelUp, true, 120), (MouseButton.Middle, true, 210), (MouseButton.WheelDown, true, 300),
                (MouseButton.WheelLeft, false, 120), (MouseButton.WheelRight, true, 400),
            ];

        var callouts = new List<StageCallout>();
        foreach ((MouseButton button, bool rightSide, double top) in places)
        {
            if (!showExtra && button is MouseButton.WheelLeft or MouseButton.WheelRight)
            {
                continue;
            }

            Point anchor = ToStage(anchors[button], flip);
            double edge = rightSide ? RightColumn : CalloutWidth;
            double elbow = rightSide ? edge - 26 : edge + 26;
            double y = top + CalloutHalfHeight;
            var line = new PointCollection { new(edge, y), new(elbow, y), anchor };
            line.Freeze();
            callouts.Add(new StageCallout(slot(button), rightSide ? RightColumn : 0, top, line, anchor.X - 3.5, anchor.Y - 3.5));
        }

        return new MouseStage(family, flip, image, placeholder)
        {
            Regions = regions,
            FixedParts = fixedParts,
            Callouts = callouts,
        };
    }

    private const string RightSideTip = "Lateral do lado direito: manda o mesmo que a do lado esquerdo, ou o que o software do fabricante definir.";

    /// <summary>Ponto da imagem → ponto do palco (880 × 470).</summary>
    public static Point ToStage(Point image, bool flip) => new(
        ImageLeft + (Scale * (flip ? ImageWidth - image.X : image.X)),
        ImageTop + (Scale * image.Y));

    private static Geometry Parse(string data)
    {
        Geometry geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }

    /// <summary>A mesma forma do outro lado (espelho no centro da imagem).</summary>
    private static Geometry Mirror(string data)
    {
        Geometry geometry = Geometry.Parse(data).Clone();
        geometry.Transform = new ScaleTransform(-1, 1, ImageWidth / 2, 0);
        PathGeometry flat = PathGeometry.CreateFromGeometry(geometry);
        flat.Freeze();
        return flat;
    }

    /// <summary>Miniatura da família para os cartões da tela inicial (espelhada no canhoto).</summary>
    public static ImageSource? ImageFor(MouseFamily family) => LoadImage(family).Image;

    /// <summary>Imagem da família (só a do simétrico existe por enquanto; as outras entram quando o usuário mandar).</summary>
    private static (ImageSource? Image, bool Placeholder) LoadImage(MouseFamily family)
    {
        string name = family switch
        {
            MouseFamily.ErgonomicRight or MouseFamily.ErgonomicLeft => "ergonomic-right",
            MouseFamily.Ambidextrous => "ambidextrous",
            MouseFamily.Compact => "compact",
            _ => "symmetric",
        };

        ImageSource? own = Resource(name);
        return own is not null ? (own, false) : (Resource("symmetric"), family != MouseFamily.Symmetric);
    }

    private static ImageSource? Resource(string name)
    {
        lock (s_images)
        {
            if (s_images.TryGetValue(name, out ImageSource? cached))
            {
                return cached;
            }

            ImageSource? image = null;
            try
            {
                if (Application.Current is null)
                {
                    return null; // fora do app (testes): sem imagem, as áreas continuam funcionando
                }

                var uri = new Uri($"pack://application:,,,/MouseNonware;component/Resources/Mice/{name}-black.png");
                if (Application.GetResourceStream(uri) is { } info)
                {
                    using Stream stream = info.Stream;
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    image = bitmap;
                }
            }
            catch (Exception ex) when (ex is IOException or UriFormatException or NotSupportedException or InvalidOperationException)
            {
                image = null; // recurso ausente: a família usa a imagem do simétrico
            }

            s_images[name] = image;
            return image;
        }
    }
}
