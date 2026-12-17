// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.App.Presentation;

namespace PocketVault.UnitTests;

public sealed class SupportLinkViewModelTests
{
    private sealed class Launcher : IExternalUriLauncher
    {
        public List<Uri> Opened { get; } = [];
        public void Open(Uri uri) => Opened.Add(uri);
    }

    [Fact]
    public void The_official_support_address_is_fixed_https_and_free_of_tracking()
    {
        Assert.Equal("https://buymeacoffee.com/pocketvault", SupportLinkViewModel.SupportUri.AbsoluteUri.TrimEnd('/'));
        Assert.Empty(SupportLinkViewModel.SupportUri.Query);
        Assert.Empty(SupportLinkViewModel.SupportUri.Fragment);
    }

    [Fact]
    public void The_link_is_visible_by_default_now_that_the_official_address_exists()
    {
        Assert.True(SupportLinkViewModel.VisibleByDefault);
        Assert.True(new SupportLinkViewModel(new Launcher()).IsVisible);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("visible", true)]
    [InlineData("hidden", false)]
    [InlineData(" HIDDEN ", false)]
    public void The_link_can_be_hidden_by_configuration_without_touching_the_registry(string? value, bool expected)
    {
        string? requested = null;
        Assert.Equal(expected, SupportLinkViewModel.ResolveVisibility(name => { requested = name; return value; }));
        Assert.Equal("POCKETVAULT_SUPPORT_LINK", requested);
    }

    [Theory]
    [InlineData(true, null, false)]
    [InlineData(true, "visible", false)]
    [InlineData(true, "hidden", false)]
    [InlineData(false, null, true)]
    [InlineData(false, "visible", true)]
    [InlineData(false, "hidden", false)]
    public void The_link_is_hidden_in_the_msix_channel_and_follows_configuration_elsewhere(bool isPackaged, string? value, bool expected)
    {
        Assert.Equal(expected, SupportLinkViewModel.ResolveVisibility(_ => value, isPackaged));
    }

    [Fact]
    public void The_msix_channel_cannot_be_overridden_by_the_environment_variable()
    {
        Assert.False(SupportLinkViewModel.ResolveVisibility(_ => "visible", isPackaged: true));
        Assert.False(new SupportLinkViewModel(new Launcher(), SupportLinkViewModel.ResolveVisibility(_ => null, isPackaged: true)).IsVisible);
        Assert.True(new SupportLinkViewModel(new Launcher(), SupportLinkViewModel.ResolveVisibility(_ => null, isPackaged: false)).IsVisible);
    }

    [Fact]
    public void The_official_address_has_a_single_source_shared_with_the_site_the_web_the_readme_and_the_help_centre()
    {
        var root = NotesEditorTests.RepositoryRoot();
        var url = PocketVault.Core.Community.ProjectLinks.SupportUrl;
        Assert.Equal(url, SupportLinkViewModel.SupportUri.AbsoluteUri.TrimEnd('/'));
        var files = new[] { "marketing/index.html", "marketing/en/index.html", "README.md",
            "docs/help-portal/content/pt-PT/comecar/apoiar-o-projeto.md", "docs/help-portal/content/en/getting-started/support-the-project.md" };
        foreach (var file in files)
        {
            var text = File.ReadAllText(Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar)));
            var found = System.Text.RegularExpressions.Regex.Matches(text, @"https://buymeacoffee\.com/[^\s""'<>)\]]*").Select(m => m.Value.TrimEnd('/', '.', ',', ';')).ToArray();
            Assert.NotEmpty(found);
            Assert.All(found, value => Assert.Equal(url, value));
        }
        // A Web usa a constante, não um literal.
        var account = File.ReadAllText(Path.Combine(root, "src", "PocketVault.Web", "Components", "Pages", "Account.razor"));
        Assert.Contains("ProjectLinks.SupportUrl", account);
        Assert.DoesNotContain("buymeacoffee.com", account);
    }

    [Fact]
    public void The_command_only_opens_the_external_page_and_nothing_else()
    {
        var launcher = new Launcher();
        var model = new SupportLinkViewModel(launcher, isVisible: true);

        Assert.True(model.IsVisible);
        model.OpenCommand.Execute(null);

        Assert.Equal([SupportLinkViewModel.SupportUri], launcher.Opened);
    }
}
