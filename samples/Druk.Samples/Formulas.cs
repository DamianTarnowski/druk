using Druk.Fonts;

namespace Druk.Samples;

/// <summary>Two pages of formulas as they stand in textbooks and reports, each under the name it is known by.</summary>
public static class Formulas
{
    private static readonly Colour Soft = Colour.Hex("666666");

    public static readonly (string Name, string Source)[] All =
    [
        ("Quadratic equation", @"x_{1,2} = \frac{-b \pm \sqrt{b^2-4ac}}{2a}"),
        ("Gaussian integral", @"\int_{-\infty}^{\infty} e^{-x^2}\,dx = \sqrt{\pi}"),
        ("Taylor series", @"f(x) = \sum_{n=0}^{\infty} \frac{f^{(n)}(a)}{n!}(x-a)^n"),
        ("Definition of the derivative", @"f'(x) = \lim_{h \to 0} \frac{f(x+h)-f(x)}{h}"),
        ("Standard deviation", @"\sigma = \sqrt{\frac{1}{N}\sum_{i=1}^{N}(x_i-\mu)^2}"),
        ("Normal distribution", @"f(x) = \frac{1}{\sigma\sqrt{2\pi}}\, e^{-\frac{1}{2}\left(\frac{x-\mu}{\sigma}\right)^2}"),
        ("Linear regression", @"\hat{\beta} = (X^\top X)^{-1} X^\top y"),
        ("Slope of a line", @"\hat{\beta}_1 = \frac{\sum_{i=1}^{n}(x_i-\bar{x})(y_i-\bar{y})}{\sum_{i=1}^{n}(x_i-\bar{x})^2}"),
        ("Coefficient of determination", @"R^2 = 1 - \frac{\sum_i (y_i - \hat{y}_i)^2}{\sum_i (y_i - \bar{y})^2}"),
        ("Softmax", @"\operatorname{softmax}(z)_i = \frac{e^{z_i}}{\sum_{j=1}^{K} e^{z_j}}"),
        ("Cross-entropy", @"L = -\frac{1}{N}\sum_{i=1}^{N}\sum_{c=1}^{C} y_{ic}\log \hat{y}_{ic}"),
        ("Attention", @"\operatorname{Attention}(Q,K,V) = \operatorname{softmax}\!\left(\frac{QK^\top}{\sqrt{d_k}}\right)V"),
        ("Bayes' theorem", @"P(A \mid B) = \frac{P(B \mid A)\,P(A)}{P(B)}"),
        ("Binomial distribution", @"P(X = k) = \binom{n}{k} p^k (1-p)^{n-k}"),
        ("Absolute value", @"|x| = \begin{cases} x & \text{if } x \ge 0 \\ -x & \text{if } x < 0 \end{cases}"),
        ("System of equations", @"\begin{cases} 2x + 3y - z = 5 \\ x - y + 4z = -1 \\ 3x + 2y + z = 7 \end{cases}"),
        ("Matrix", @"A = \begin{pmatrix} a_{11} & a_{12} & \cdots & a_{1n} \\ a_{21} & a_{22} & \cdots & a_{2n} \\ \vdots & \vdots & \ddots & \vdots \\ a_{m1} & a_{m2} & \cdots & a_{mn} \end{pmatrix}"),
        ("Rotation", @"R(\theta) = \begin{bmatrix} \cos\theta & -\sin\theta \\ \sin\theta & \cos\theta \end{bmatrix}"),
        ("Determinant", @"\begin{vmatrix} a & b \\ c & d \end{vmatrix} = ad - bc"),
        ("Extended matrix", @"\left[\begin{array}{cc|c} 1 & 2 & 3 \\ 4 & 5 & 6 \end{array}\right]"),
        ("Square of a sum", @"\begin{aligned} (a+b)^2 &= (a+b)(a+b) \\ &= a^2 + ab + ba + b^2 \\ &= a^2 + 2ab + b^2 \end{aligned}"),
        ("Maxwell's equations", @"\begin{aligned} \nabla \cdot \mathbf{E} &= \frac{\rho}{\varepsilon_0} & \nabla \cdot \mathbf{B} &= 0 \\ \nabla \times \mathbf{E} &= -\frac{\partial \mathbf{B}}{\partial t} & \nabla \times \mathbf{B} &= \mu_0\mathbf{J} + \mu_0\varepsilon_0\frac{\partial \mathbf{E}}{\partial t} \end{aligned}"),
        ("Schrödinger equation", @"i\hbar\frac{\partial}{\partial t}\Psi(\mathbf{r},t) = \left[-\frac{\hbar^2}{2m}\nabla^2 + V(\mathbf{r},t)\right]\Psi(\mathbf{r},t)"),
        ("Fourier transform", @"\hat{f}(\xi) = \int_{\mathbb{R}} f(x)\, e^{-2\pi i x \xi}\,dx"),
        ("Stokes' theorem", @"\oint_{\partial S} \mathbf{F} \cdot d\mathbf{r} = \iint_S (\nabla \times \mathbf{F}) \cdot d\mathbf{S}"),
        ("Cauchy–Schwarz inequality", @"\left(\sum_{k=1}^n a_k b_k\right)^{\!2} \le \left(\sum_{k=1}^n a_k^2\right)\left(\sum_{k=1}^n b_k^2\right)"),
        ("Euler's product", @"\zeta(s) = \sum_{n=1}^{\infty}\frac{1}{n^s} = \prod_{p} \frac{1}{1-p^{-s}}"),
        ("Golden ratio", @"\varphi = 1 + \cfrac{1}{1 + \cfrac{1}{1 + \cfrac{1}{1 + \cdots}}} = \frac{1+\sqrt{5}}{2}"),
        ("Roots in roots", @"\sqrt{1+\sqrt{1+\sqrt{1+\sqrt[3]{x}}}}"),
        ("Fractions in fractions", @"\frac{\frac{a}{b}+\frac{c}{d}}{1-\frac{ac}{bd}}"),
        ("The number e", @"e = \lim_{n\to\infty}\left(1+\frac{1}{n}\right)^{\!n} \approx 2.718"),
        ("Continuity", @"\forall \varepsilon > 0 \; \exists \delta > 0 : |x - x_0| < \delta \implies |f(x) - f(x_0)| < \varepsilon"),
        ("Sum over pairs", @"\sum_{\substack{1 \le i \le n \\ i \ne j}} w_{ij}\, x_i x_j"),
        ("Braces", @"\underbrace{1 + 1 + \cdots + 1}_{n \text{ times}} = n, \quad \overbrace{a \cdot a \cdots a}^{k} = a^k"),
        ("Net present value", @"\mathrm{NPV} = \sum_{t=0}^{T} \frac{\mathrm{CF}_t}{(1+r)^t}"),
        ("Loan instalment", @"R = K \cdot q^N \cdot \frac{q - 1}{q^N - 1}, \quad q = 1 + \frac{r}{12}"),
        ("Compound interest", @"A = P\left(1+\frac{r}{n}\right)^{nt}"),
        ("Margin", @"\text{margin} = \frac{\text{price} - \text{cost}}{\text{price}} \cdot 100\%"),
        ("A reaction", @"2\,\mathrm{H_2} + \mathrm{O_2} \xrightarrow{\text{spark}} 2\,\mathrm{H_2O}"),
        ("Gravitation", @"F = G\,\frac{m_1 m_2}{r^2}, \quad G \approx 6.674 \times 10^{-11}\ \mathrm{N\,m^2/kg^2}"),
        ("Accents", @"\vec{F} = m\ddot{\vec{x}}, \quad \overline{z_1 z_2} = \bar{z}_1 \bar{z}_2, \quad \widehat{ABC}, \quad \overrightarrow{AB}"),
        ("In a frame and in colour", @"\boxed{E = mc^2} \qquad \textcolor{red}{a^2} + \textcolor{blue}{b^2} = c^2"),
    ];

    public static Document Make()
    {
        var cells = All.Select(one => (Block)new Column(new Paragraph(one.Name) { Style = new() { Size = 7.5, Colour = Soft } }, Formula.Read(one.Source, new() { Size = 10.5 }).Drawing) { Gap = 3 }).ToArray();
        return new()
        {
            Font = Liberation.Sans,
            Title = "Formulas",
            Language = "en-GB",
            Page = new() { Margins = Units.Mm(16) },
            Gap = 13,
            Body = [new Heading(1, "Formulas"), .. cells.Chunk(2).Select(pair => (Block)new Row([.. pair]) { Gap = 14 })],
        };
    }
}
