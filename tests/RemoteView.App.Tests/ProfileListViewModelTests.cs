using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>Settings → 자격 증명 프로필 (CM-07, D2): the rows, new/edit through the profile editor, delete with the usage.</summary>
public sealed class ProfileListViewModelTests
{
    [Fact]
    public void Items_ShowNameAccountAndUsage()
    {
        var app = ProfileSample.Create();

        var profiles = app.CreateSettings().Profiles;

        Assert.False(profiles.IsEmpty);
        Assert.Equal(
            [
                new ProfileRow(ProfileSample.Ops, "운영 관리자", @"CONTOSO\admin", string.Format(Strings.Profiles_UsageFolders, 1), 0, 1),
                new ProfileRow(ProfileSample.Dev, "개발 계정", "dev", string.Format(Strings.Profiles_UsageConnections, 1), 1, 0),
            ],
            profiles.Items);
    }

    [Fact]
    public void Items_UnusedProfileWithoutAccount_SaysSo()
    {
        var app = TestApp.WithSample();
        app.Catalog.AddProfile(new CredentialProfile { Id = Guid.NewGuid(), Name = "빈 프로필" });

        var row = Assert.Single(app.CreateSettings().Profiles.Items);

        Assert.Equal(Strings.SessionInfo_NoValue, row.Account);
        Assert.Equal(Strings.Profiles_UsageNone, row.Usage);
    }

    [Fact]
    public void Empty_ShowsTheEmptyState()
    {
        var profiles = TestApp.WithSample().CreateSettings().Profiles;

        Assert.True(profiles.IsEmpty);
        Assert.False(profiles.EditCommand.CanExecute(null));
        Assert.False(profiles.DeleteCommand.CanExecute(null));
        Assert.True(profiles.NewCommand.CanExecute(null));
    }

    [Fact]
    public async Task New_SavedProfile_IsListedAndSelected()
    {
        var app = TestApp.WithSample();
        app.UseRealModals();
        app.Dialogs.OnShowAsync = async (viewModel, _) =>
        {
            var editor = Assert.IsType<CredentialProfileEditorViewModel>(viewModel);
            Assert.True(editor.IsNew);
            editor.Name = "운영 관리자";
            editor.UserName = "admin";
            editor.Password = DummySecrets.Password;
            await editor.PrimaryCommand.ExecuteAsync(null);
            return editor.Result;
        };
        var profiles = app.CreateSettings().Profiles;

        await profiles.NewCommand.ExecuteAsync(null);

        var row = Assert.Single(profiles.Items);
        Assert.Equal("운영 관리자", row.Name);
        Assert.Same(row, profiles.Selected);
        Assert.DoesNotContain(DummySecrets.Password, System.Text.Json.JsonSerializer.Serialize(app.Store.Saved.CredentialProfiles), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_OpensTheEditorForTheProfile_AndShowsTheNewValues()
    {
        var app = ProfileSample.Create();
        app.UseRealModals();
        app.Dialogs.OnShowAsync = async (viewModel, _) =>
        {
            var editor = Assert.IsType<CredentialProfileEditorViewModel>(viewModel);
            Assert.Equal("개발 계정", editor.Name);
            editor.Domain = "LAB";
            await editor.PrimaryCommand.ExecuteAsync(null);
            return editor.Result;
        };
        var profiles = app.CreateSettings().Profiles;
        profiles.Selected = profiles.Items[1];

        await profiles.EditCommand.ExecuteAsync(null);

        Assert.Equal(@"LAB\dev", profiles.Items[1].Account);
        Assert.Equal(ProfileSample.Dev, profiles.Selected?.Id);
    }

    [Fact]
    public async Task Edit_DoubleClickedRow_IsTheOneEdited()
    {
        var app = ProfileSample.Create();
        app.UseRealModals();
        CredentialProfileEditorViewModel? shown = null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            shown = (CredentialProfileEditorViewModel)viewModel!;
            return false;
        };
        var profiles = app.CreateSettings().Profiles;
        profiles.Selected = profiles.Items[0];

        await profiles.EditCommand.ExecuteAsync(profiles.Items[1]);

        Assert.Equal("개발 계정", shown?.Name);
        Assert.Equal(ProfileSample.Dev, profiles.Selected?.Id);
    }

    [Fact]
    public async Task Delete_AsksWithTheUsage_ThenSwitchesTheUsersToPrompt()
    {
        var app = ProfileSample.Create();
        var profiles = app.CreateSettings().Profiles;
        profiles.Selected = profiles.Items[0];

        await profiles.DeleteCommand.ExecuteAsync(null);

        var (title, message) = Assert.Single(app.Dialogs.Confirms);
        Assert.Equal(Strings.Profiles_DeleteTitle, title);
        Assert.Equal(
            string.Format(Strings.Profiles_DeleteMessage, "운영 관리자") + Environment.NewLine + string.Format(Strings.Profiles_DeleteFolders, 1),
            message);
        Assert.Null(app.Catalog.FindProfile(ProfileSample.Ops));
        var folder = (FolderNode)app.Catalog.Find(TestApp.Operations)!;
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "admin", Domain = "CONTOSO" }, folder.Settings.Credentials);
        Assert.Equal(ProfileSample.Dev, Assert.Single(profiles.Items).Id);
        Assert.Equal(ProfileSample.Dev, profiles.Selected?.Id);
        Assert.Single(app.Store.Saved.CredentialProfiles);
    }

    [Theory]
    [InlineData(2, 0, "connections")]
    [InlineData(0, 3, "folders")]
    [InlineData(2, 1, "both")]
    [InlineData(0, 0, "none")]
    public void DeleteMessage_CountsConnectionsAndFolders(int connections, int folders, string kind)
    {
        var row = new ProfileRow(Guid.NewGuid(), "운영", "admin", "-", connections, folders);
        var question = string.Format(Strings.Profiles_DeleteMessage, "운영");
        var expected = kind switch
        {
            "connections" => question + Environment.NewLine + string.Format(Strings.Profiles_DeleteConnections, connections),
            "folders" => question + Environment.NewLine + string.Format(Strings.Profiles_DeleteFolders, folders),
            "both" => question + Environment.NewLine + string.Format(Strings.Profiles_DeleteBoth, connections, folders),
            _ => question,
        };

        Assert.Equal(expected, ProfileListViewModel.DeleteMessage(row));
        Assert.Contains("'연결 시 묻기'", string.Format(Strings.Profiles_DeleteConnections, 3), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_Cancelled_KeepsTheProfile()
    {
        var app = ProfileSample.Create();
        app.Dialogs.ConfirmResult = false;
        var profiles = app.CreateSettings().Profiles;
        profiles.Selected = profiles.Items[1];

        await profiles.DeleteCommand.ExecuteAsync(null);

        Assert.NotNull(app.Catalog.FindProfile(ProfileSample.Dev));
        Assert.Equal(2, profiles.Items.Count);
        Assert.Equal(0, app.Store.SaveCount);
    }

    [Fact]
    public void ReadOnlyCatalog_DisablesEveryChange()
    {
        var document = ProfileSample.Document(new FakeCredentialProtector());
        var app = new TestApp(document, loadFailure: new Core.Abstractions.DataStoreException("broken"));
        var profiles = app.CreateSettings().Profiles;

        Assert.True(profiles.IsReadOnly);
        Assert.False(profiles.NewCommand.CanExecute(null));
    }

    [Fact]
    public void CatalogChange_WhileOpen_RefreshesTheRows_UntilDetached()
    {
        var app = ProfileSample.Create();
        var profiles = app.CreateSettings().Profiles;

        app.Catalog.AddProfile(new CredentialProfile { Id = Guid.NewGuid(), Name = "세 번째" });
        Assert.Equal(3, profiles.Items.Count);

        profiles.Detach();
        app.Catalog.AddProfile(new CredentialProfile { Id = Guid.NewGuid(), Name = "네 번째" });
        Assert.Equal(3, profiles.Items.Count);
    }
}
