using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>
/// CM-07 "자격 증명 선택" (M4 §4.8, DESIGN-SYSTEM §3.3) through the connection editor: the four ways load and build, the
/// inherited summary and its origin, the profile preview, switching ways, validation and "새 프로필". Stored passwords
/// are never decrypted.
/// </summary>
public sealed class CredentialsSectionViewModelTests
{
    private static ConnectionEditorViewModel Edit(TestApp app, Guid id)
    {
        var editor = app.CreateEditor();
        editor.InitializeEdit(id);
        return editor;
    }

    private static ConnectionNode Saved(TestApp app, Guid id) =>
        Assert.IsType<ConnectionNode>(app.Store.Saved.Nodes.Single(node => node.Id == id));

    [Fact]
    public void Choices_AreInheritPromptDirectProfileWithAutomationIds()
    {
        var editor = TestApp.WithSample().CreateEditor();

        Assert.Equal(
            [CredentialChoice.Inherit, CredentialChoice.Prompt, CredentialChoice.Direct, CredentialChoice.Profile],
            editor.Credentials.Choices.Select(choice => choice.Value));
        Assert.Equal(
            [Strings.Editor_UseParent, Strings.Editor_CredentialPrompt, Strings.Editor_CredentialDirect, Strings.Editor_CredentialProfile],
            editor.Credentials.Choices.Select(choice => choice.Label));
        Assert.Equal("Modal.ConnectionEditor.Credentials.Mode.Direct", editor.Credentials.Choices[2].AutomationId);
        Assert.Equal("Modal.ConnectionEditor", editor.Credentials.AutomationPrefix);
    }

    [Fact]
    public void Load_NoOwnGroup_InheritsAndSummarizesTheFolderProfile()
    {
        var app = ProfileSample.Create();

        var credentials = Edit(app, TestApp.Db01).Credentials;

        Assert.Equal(CredentialChoice.Inherit, credentials.Choice);
        Assert.True(credentials.IsInherit);
        Assert.False(credentials.HasAccountFields);
        Assert.Equal(string.Format(Strings.Editor_SummaryProfile, "운영 관리자"), credentials.InheritedSummary);
        Assert.Equal(string.Format(Strings.Editor_OriginFolder, "운영"), credentials.InheritedOrigin);
        Assert.Null(credentials.Build(protectPassword: true));
    }

    [Fact]
    public void Load_TopLevelConnection_InheritsTheDefaults()
    {
        var credentials = Edit(TestApp.WithSample(), TestApp.JumpHost).Credentials;

        Assert.Equal(CredentialChoice.Inherit, credentials.Choice);
        Assert.Equal(Strings.Editor_CredentialPrompt, credentials.InheritedSummary);
        Assert.Equal(Strings.Editor_OriginDefaults, credentials.InheritedOrigin);
    }

    [Fact]
    public void Load_DirectGroup_ShowsTheAccountAndKeepsTheStoredPasswordWithoutDecrypting()
    {
        var app = ProfileSample.Create();
        var stored = ((ConnectionNode)app.Catalog.Find(TestApp.Web01)!).Settings.Credentials!.Password;

        var credentials = Edit(app, TestApp.Web01).Credentials;

        Assert.Equal(CredentialChoice.Direct, credentials.Choice);
        Assert.Equal("admin", credentials.UserName);
        Assert.Equal("CONTOSO", credentials.Domain);
        Assert.True(credentials.HasStoredPassword);
        Assert.Equal(Strings.Editor_PasswordStored, credentials.PasswordPlaceholder);
        Assert.Equal(string.Empty, credentials.Password);
        Assert.Equal(
            new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "admin", Domain = "CONTOSO", Password = stored },
            credentials.Build(protectPassword: true));
        Assert.Equal(0, app.Protector.UnprotectCalls);
        Assert.Equal(0, app.Protector.ProtectCalls);
    }

    [Fact]
    public void Load_ProfileGroup_SelectsTheProfileAndPreviewsItsAccountOnly()
    {
        var app = ProfileSample.Create();

        var credentials = Edit(app, TestApp.Files01).Credentials;

        Assert.Equal(CredentialChoice.Profile, credentials.Choice);
        Assert.Equal(ProfileSample.Dev, credentials.SelectedProfile?.Id);
        Assert.Equal("dev", credentials.ProfileAccount);
        Assert.Equal(["운영 관리자", "개발 계정"], credentials.Profiles.Select(profile => profile.Label));
        Assert.Equal(@"CONTOSO\admin", credentials.Profiles[0].Account);
        Assert.Equal(
            new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = ProfileSample.Dev },
            credentials.Build(protectPassword: true));
        Assert.Equal(0, app.Protector.UnprotectCalls);
    }

    [Fact]
    public async Task Load_MissingProfile_IsShownAsNotFoundAndKeptWhenSaving()
    {
        var app = ProfileSample.Create();
        var editor = Edit(app, ProfileSample.Orphan);
        var credentials = editor.Credentials;

        Assert.Equal(CredentialChoice.Profile, credentials.Choice);
        Assert.True(credentials.SelectedProfile?.IsMissing);
        Assert.Equal(Strings.Editor_ProfileMissing, credentials.SelectedProfile?.Label);
        Assert.Equal(Strings.Editor_ProfileMissingHint, credentials.ProfileAccount);

        // Renaming a connection from a damaged file is not blocked by its broken reference (it still resolves to "ask").
        editor.Name = "orphan-renamed";
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.True(editor.Result);
        Assert.Equal(ProfileSample.Missing, Saved(app, ProfileSample.Orphan).Settings.Credentials!.ProfileId);
        Assert.Equal(CredentialMode.Prompt, app.Catalog.Resolve(ProfileSample.Orphan).Credentials.Mode);
    }

    [Fact]
    public async Task Save_PromptChoice_StoresUserNameAndDomainWithoutPassword()
    {
        var app = ProfileSample.Create();
        var editor = Edit(app, TestApp.JumpHost);

        editor.Credentials.Choice = CredentialChoice.Prompt;
        editor.Credentials.UserName = " ops ";
        editor.Credentials.Domain = "CONTOSO";
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(
            new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "ops", Domain = "CONTOSO" },
            Saved(app, TestApp.JumpHost).Settings.Credentials);
    }

    [Fact]
    public async Task Save_ProfileChoice_UsesTheProfileAndResolvesItsValues()
    {
        var app = ProfileSample.Create();
        var editor = Edit(app, TestApp.JumpHost);

        editor.Credentials.Choice = CredentialChoice.Profile;
        editor.Credentials.SelectedProfile = editor.Credentials.Profiles.Single(profile => profile.Id == ProfileSample.Ops);
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.True(editor.Result);
        Assert.Equal(
            new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = ProfileSample.Ops },
            Saved(app, TestApp.JumpHost).Settings.Credentials);
        var resolved = app.Catalog.Resolve(TestApp.JumpHost);
        Assert.Equal(CredentialMode.Direct, resolved.Credentials.Mode);
        Assert.Equal("admin", resolved.Credentials.UserName);
        Assert.Equal(ProfileSample.Ops, resolved.CredentialProfileId);
    }

    [Fact]
    public void Choice_FromInheritToDirect_FillsTheInheritedAccountButNeverItsPassword()
    {
        var app = ProfileSample.Create();
        var credentials = Edit(app, TestApp.Db01).Credentials;

        credentials.Choice = CredentialChoice.Direct;

        Assert.Equal("admin", credentials.UserName);
        Assert.Equal("CONTOSO", credentials.Domain);
        Assert.False(credentials.HasStoredPassword);
        Assert.Equal(
            new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "admin", Domain = "CONTOSO" },
            credentials.Build(protectPassword: true));
    }

    [Fact]
    public void Choice_FromProfileToPrompt_FillsTheProfileAccount()
    {
        var credentials = Edit(ProfileSample.Create(), TestApp.Files01).Credentials;

        credentials.Choice = CredentialChoice.Prompt;

        Assert.Equal("dev", credentials.UserName);
        Assert.Equal(string.Empty, credentials.Domain);
    }

    [Fact]
    public void Choice_AwayAndBackToDirect_KeepsTheOwnAccountAndStoredPassword()
    {
        var app = ProfileSample.Create();
        var stored = ((ConnectionNode)app.Catalog.Find(TestApp.Web01)!).Settings.Credentials!.Password;
        var credentials = Edit(app, TestApp.Web01).Credentials;

        credentials.Choice = CredentialChoice.Inherit;
        Assert.Null(credentials.Build(protectPassword: true));
        credentials.Choice = CredentialChoice.Direct;

        Assert.Equal("admin", credentials.UserName);
        Assert.True(credentials.HasStoredPassword);
        Assert.Equal(stored, credentials.Build(protectPassword: true)!.Password);
    }

    [Fact]
    public void Choice_ToProfile_SelectsTheFirstProfile()
    {
        var credentials = Edit(ProfileSample.Create(), TestApp.JumpHost).Credentials;

        credentials.Choice = CredentialChoice.Profile;

        Assert.Equal(ProfileSample.Ops, credentials.SelectedProfile?.Id);
        Assert.Equal(@"CONTOSO\admin", credentials.ProfileAccount);
    }

    [Fact]
    public async Task Save_ProfileChoiceWithoutProfiles_ShowsTheRequiredErrorOnTheBasicSection()
    {
        var app = TestApp.WithSample();
        var editor = Edit(app, TestApp.JumpHost);
        editor.SelectedSection = EditorSection.Security;

        editor.Credentials.Choice = CredentialChoice.Profile;
        Assert.True(editor.Credentials.HasNoProfiles);
        Assert.Equal(Strings.Editor_NoProfiles, editor.Credentials.ProfileAccount);
        Assert.Null(editor.Credentials.GetFirstError(nameof(CredentialsSectionViewModel.SelectedProfile)));
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.False(editor.Result);
        Assert.Equal(EditorSection.Basic, editor.SelectedSection);
        Assert.Equal(Strings.Validation_ProfileRequired, editor.Credentials.GetFirstError(nameof(CredentialsSectionViewModel.SelectedProfile)));
        Assert.Equal(0, app.Store.SaveCount);
    }

    [Fact]
    public void SelectedFolder_Changed_RefreshesTheInheritedSummary()
    {
        var app = ProfileSample.Create();
        var editor = app.CreateEditor();
        editor.InitializeNew(null);
        Assert.Equal(Strings.Editor_OriginDefaults, editor.Credentials.InheritedOrigin);

        editor.SelectedFolder = editor.Folders.Single(folder => folder.Id == TestApp.Operations);

        Assert.Equal(string.Format(Strings.Editor_SummaryProfile, "운영 관리자"), editor.Credentials.InheritedSummary);
        Assert.Equal(string.Format(Strings.Editor_OriginFolder, "운영"), editor.Credentials.InheritedOrigin);
    }

    [Fact]
    public void InheritedSummary_DirectFolder_ShowsTheAccount()
    {
        var protector = new FakeCredentialProtector();
        var document = TestApp.SampleDocument(protector);
        var index = document.Nodes.FindIndex(node => node.Id == TestApp.Development);
        document.Nodes[index] = ((FolderNode)document.Nodes[index]) with
        {
            Settings = new SettingsOverrides
            {
                Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "builder", Domain = "LAB", Password = protector.Protect(DummySecrets.Password) },
            },
        };

        var credentials = Edit(new TestApp(document), TestApp.Build01).Credentials;

        Assert.Equal(string.Format(Strings.Editor_SummaryWithAccount, Strings.Editor_CredentialDirect, @"LAB\builder"), credentials.InheritedSummary);
        Assert.Equal(credentials.InheritedSummary + " " + credentials.InheritedOrigin, credentials.InheritedText);
    }

    [Fact]
    public async Task NewProfile_SavedInTheProfileEditor_IsSelected()
    {
        var app = TestApp.WithSample();
        app.UseRealModals();
        app.Dialogs.OnShowAsync = async (viewModel, _) =>
        {
            var profile = Assert.IsType<CredentialProfileEditorViewModel>(viewModel);
            profile.Name = "새 계정";
            profile.UserName = "ops2";
            await profile.PrimaryCommand.ExecuteAsync(null);
            return profile.Result;
        };
        var editor = Edit(app, TestApp.JumpHost);

        await editor.Credentials.NewProfileCommand.ExecuteAsync(null);

        var created = Assert.Single(app.Catalog.CredentialProfiles);
        Assert.Equal(CredentialChoice.Profile, editor.Credentials.Choice);
        Assert.Equal(created.Id, editor.Credentials.SelectedProfile?.Id);
        Assert.Equal("ops2", editor.Credentials.ProfileAccount);
        Assert.True(editor.IsDirty);
        Assert.Single(app.Store.Saved.CredentialProfiles); // The profile is saved on its own, before the connection.
    }

    [Fact]
    public async Task NewProfile_Cancelled_ChangesNothing()
    {
        var app = TestApp.WithSample();
        app.UseRealModals();
        var editor = Edit(app, TestApp.JumpHost);

        await editor.Credentials.NewProfileCommand.ExecuteAsync(null);

        Assert.Equal(CredentialChoice.Inherit, editor.Credentials.Choice);
        Assert.False(editor.IsDirty);
        Assert.Empty(app.Catalog.CredentialProfiles);
        Assert.Equal([typeof(CredentialProfileEditorViewModel)], app.Dialogs.Requested);
    }

    [Fact]
    public void NewProfile_ReadOnlyCatalog_IsDisabled()
    {
        var app = new TestApp(loadFailure: new Core.Abstractions.DataStoreException("broken"));

        var editor = app.CreateEditor();
        editor.InitializeNew(null);

        Assert.False(editor.Credentials.CanCreateProfile);
        Assert.False(editor.Credentials.NewProfileCommand.CanExecute(null));
    }

    [Fact]
    public void Edited_IsRaisedByUserChangesOnly()
    {
        var app = ProfileSample.Create();
        var editor = app.CreateEditor();
        var edits = 0;
        editor.Credentials.Edited += (_, _) => edits++;

        editor.InitializeEdit(TestApp.Web01);
        Assert.Equal(0, edits);
        Assert.False(editor.IsDirty);

        editor.Credentials.Domain = "FABRIKAM";

        Assert.Equal(1, edits);
        Assert.True(editor.IsDirty);
    }

    [Fact]
    public async Task TypedPassword_IsProtectedOnSave_AndDroppedFromTheSection()
    {
        var app = ProfileSample.Create();
        var editor = Edit(app, TestApp.Web01);

        editor.Credentials.Password = DummySecrets.Password;
        await editor.PrimaryCommand.ExecuteAsync(null);

        var password = Saved(app, TestApp.Web01).Settings.Credentials!.Password!;
        Assert.DoesNotContain(DummySecrets.Password, password.Data, StringComparison.Ordinal);
        Assert.Equal(DummySecrets.Password, app.Protector.Unprotect(password));
        Assert.Equal(string.Empty, editor.Credentials.Password);
    }
}
