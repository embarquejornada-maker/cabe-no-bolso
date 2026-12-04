namespace CabeNoBolso;

public sealed class PageRenderer(IWebHostEnvironment env)
{
    public string LoginPage() => ReadPage("login.html");

    public string CreatePasswordPage() => ReadPage("criar-senha.html");

    public string Stylesheet() => ReadPage("auth.css");

    public string AuthenticatedApp()
    {
        var html = File.ReadAllText(FindIndex());
        const string tag = "<div class=\"top-tag\">Compre com mais clareza, no seu ritmo</div></header>";
        const string withLogout = """
            <div class="top-end"><div class="top-tag">Compre com mais clareza, no seu ritmo</div><button type="button" class="ghost" id="sair">Sair</button></div></header>
            """;
        if (html.Contains(tag, StringComparison.Ordinal))
            html = html.Replace(tag, withLogout.Trim(), StringComparison.Ordinal);
        else if (html.Contains("</header>", StringComparison.Ordinal))
            html = html.Replace("</header>", "<button type=\"button\" class=\"ghost\" id=\"sair\">Sair</button></header>", StringComparison.Ordinal);

        const string style = "<style>.top-end{display:flex;align-items:center;gap:12px}#sair{padding:8px 14px;flex:none}</style>";
        html = html.Replace("</head>", style + "</head>", StringComparison.Ordinal);

        const string script = """
            <script>
            document.getElementById('sair')?.addEventListener('click', async function () {
              await fetch('/api/sair', { method: 'POST', credentials: 'same-origin' });
              location.href = '/login.html';
            });
            </script>
            """;
        html = html.Replace("</body>", script + "</body>", StringComparison.Ordinal);
        return html;
    }

    private string ReadPage(string name)
    {
        var path = Path.Combine(env.ContentRootPath, "Pages", name);
        return File.ReadAllText(path);
    }

    private string FindIndex()
    {
        var candidates = new[]
        {
            Path.Combine(env.ContentRootPath, "index.html"),
            Path.Combine(env.ContentRootPath, "..", "index.html")
        };
        foreach (var candidate in candidates)
        {
            var full = Path.GetFullPath(candidate);
            if (File.Exists(full))
                return full;
        }

        throw new FileNotFoundException("Não achei o index.html do Cabe no Bolso.");
    }
}
