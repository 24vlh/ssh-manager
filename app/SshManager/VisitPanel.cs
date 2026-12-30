using System.Windows.Controls;
using Jsy.Desktop;

namespace SshManager.Window;

/// <summary>On the way to a server. One panel, whose content follows what the server answers.</summary>
internal sealed class VisitPanel
{
    private readonly MainWindow window;
    private readonly IVisit visit;
    private readonly Action<Place> arrived;
    private readonly Action ended;
    private bool isOver;
    private readonly SidePanel panel = new() { HelpSubject = "servers" };
    private readonly SidePanel? from;
    private readonly CancellationTokenSource stop = new();
    private ServerKey? trusted;

    /// <param name="ended">The way is over, wherever it led.</param>
    public VisitPanel(MainWindow window, IVisit visit, Action<Place> arrived, Action ended)
    {
        // A server can answer before this panel opens. Then the one where the person pressed Connect is done too.
        (this.window, this.visit, this.arrived, from) = (window, visit, arrived, window.Panel);
        this.ended = ended;
        panel.Closed += (_, _) => { stop.Cancel(); End(); };
    }

    /// <summary>The way is over, also when it ended before a panel opened. What was typed on it goes now.</summary>
    private void End()
    {
        if (isOver) return;
        isOver = true;
        visit.Dispose();
        ended();
    }

    /// <summary>The panel opens only when the way takes longer than a moment, or when a step needs the person.</summary>
    public async Task Begin()
    {
        var first = visit.Go(stop.Token);
        if (await Task.WhenAny(first, Task.Delay(400)) != first) Wait(T("Connecting"));
        await Follow(first);
    }

    private Command Cancel => new(T("Cancel"), window.ClosePanel);

    private void Wait(string doing)
    {
        panel.Title = visit.Address;
        panel.Body = new Route(new PanelLine("laptop", T("This PC")), new PanelLine("server", visit.Address)) { Text = doing, State = RouteState.Running };
        panel.SetCommands(new Command(T("Stop"), window.ClosePanel));
        window.Open(panel);
    }

    private async Task Follow(Task<VisitStep> next)
    {
        VisitStep step;
        try { step = await next; }
        // Somebody pressed Stop, or answered “Not now” to a question on the way.
        catch (OperationCanceledException)
        {
            if (window.Panel == panel) window.ClosePanel();
            End();
            return;
        }
        // The way can't be gone at all, for example because nobody has compared the key of the server in front. It is said here, where the person looks.
        catch (DeskProblem refused)
        {
            if (stop.IsCancellationRequested) return;
            Fail(T("You are not connected to {0}", visit.Address), refused.Message, "", "");
            window.Open(panel);
            return;
        }
        switch (step)
        {
            case Arrived there: if (window.Panel is { } open && (open == panel || open == from)) window.ClosePanel(); End(); arrived(there.Place); return;
            case FirstTime first: Show(first); break;
            // On a Git site nobody logs in with a password. The key goes there on a page of the site.
            case NoKeyFits { Login: "git" } git: End(); window.Open(GitPanels.NewSite(window, window.Desk.Sites.FirstOrDefault(site => site.Address == git.Address) ?? new(git.Address, git.Address) { Trusted = trusted })); return;
            case NoKeyFits none: Show(none); break;
            case OpensMore more: Show(more); break;
            case OtherServerKey other: Show(other); break;
            case NoAnswer silent: Fail(T("{0} doesn't answer", silent.Address), silent.Why, silent.Details, T("Is it switched on, and is this PC in the right network?")); break;
            case ClosedAtOnce shut: Fail(T("{0} ended the connection", shut.Address), T("It said nothing before."), shut.Details, T("After a few failed logins many servers let a PC wait for some minutes. Then it works again by itself. If no login failed, the port may be a wrong one.")); break;
        }
        window.Open(panel);
    }

    private void Show(FirstTime step)
    {
        panel.Title = T("Is this your server?");
        panel.Detail = T("You connect to {0} for the first time", step.Address);
        var pasted = new ServerKeyField(step.Key, visit, T("You have none? Then leave this empty, and go on only if the address is right and you trust the network you are in, for example your own at home."), stop.Token);
        panel.Body = new Stack(
            new Fingerprint(T("Its {0} key", step.Key.Kind), step.Key.Value) { CanCompare = false },
            Words.Body(T("The server proves with this key who it is. Many providers show it on their page. Paste it here, and we compare.")),
            pasted.View,
            new Disclosure(T("Where do I find it on the server?"), T("Hide this"), new Instructions()
                .Add(T("Type this line on the server itself"), T("At its keyboard, or where you are logged in already."), "ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub", T("Line for the server"))
                .Add(T("Paste the answer above"))),
            Words.Small(T("From now on we know this key. If another one ever answers here, we stop before anything is sent.")),
            step.NotUsed.IsEmpty ? null! : new Fact(T("Not used from your line"), string.Join("  ", step.NotUsed)));
        var trust = new Command(T("This is my server"), () => { Wait(T("Looking for the key that fits")); return Follow(visit.Trust(trusted = pasted.Same ?? step.Key, stop.Token)); }) { IsDeliberate = true };
        pasted.Changed += () => trust.Off = pasted.Hold;
        panel.SetCommands(Cancel, trust);
    }

    private void Show(NoKeyFits step)
    {
        if (window.Desk.Now.Usable.IsEmpty) Offer(step);
        else if (step.Shown.IsEmpty) Choose(step);
        else PutThere(step);
    }

    /// <summary>The server knows one of the keys already, and only the person can say which. It sees no other one.</summary>
    private void Choose(NoKeyFits step)
    {
        panel.Title = T("Which key opens it?");
        panel.Detail = step.Login + "@" + step.Address;
        var key = KeyPicker.ForServer(window);
        key.Choose(key.Options.First(option => !step.Shown.Contains(option.Value)).Value);
        panel.Body = new Stack(
            Words.Body(T("Choose the key that this server knows. It sees only the public half of this one.")),
            new Field(T("_Key"), key),
            Say.Way("generateKey", T("It doesn't know any of them yet"), T("Put a key there now"), () => PutThere(step)));
        panel.SetCommands(step.Shown.IsEmpty ? Cancel : new Command(T("Back"), () => PutThere(step)), new Command(T("Try this key"), () => { Wait(T("Trying the key")); return Follow(visit.TryKey(key.Chosen!.Value, stop.Token)); }));
    }

    private void PutThere(NoKeyFits step)
    {
        // Without passwords on the server there is only one way.
        if (!step.TakesPassword) { ByHand(step, step.Shown.FirstOrDefault() ?? window.Desk.Now.Usable[0].Name, step.Name); return; }
        panel.Title = step.Shown.Length > 1 ? T("The server doesn't know these keys yet") : T("The server doesn't know your key yet");
        panel.Detail = step.Login + "@" + step.Address;
        string seen = step.Shown.Length switch { 0 => "", 1 => T("It was shown one public key, {0}.", step.Shown[0]) + " ", _ => Count("It was shown {0} public key, {1}.", "It was shown {0} public keys, {1}.", step.Shown.Length, Say.Together(step.Shown)) + " " };
        var key = KeyPicker.ForServer(window);
        key.Choose(step.Shown.FirstOrDefault() ?? key.Options[0].Value);
        var name = new TextBox { Text = step.Name };
        var password = new SecretField(T("_Password of {0} on this server", step.Login));
        var form = new Form(password, new Field(T("_Key"), key, T("Its public half goes to the server. The secret half stays in your vault.")), new Field(T("_Name"), name, T("In a terminal you then type ssh and this name.")));
        var way = Say.Way("copy", T("I have no password for it"), T("Get a line for whoever looks after the server"), () => ByHand(step, key.Chosen!.Value, name.Text.Trim()));
        panel.Body = new Stack(Words.Body(seen + T("Type the password once. Then the key below goes there, and from now on it opens the server.")), form, Another(step)!, way);
        panel.SetCommands(Cancel, form.Submit(T("Put the key there and connect"), async () =>
        {
            using var typed = password.Taken();
            var next = await visit.PutKey(typed, key.Chosen!.Value, name.Text.Trim(), stop.Token);
            if (next is null) password.Wrong(T("The server refused this password. After several wrong ones, some servers block you for a while."));
            else await Follow(Task.FromResult(next));
        }));
    }

    /// <summary>The way back to the choice, while there is a key that the server hasn't seen.</summary>
    private LineButton? Another(NoKeyFits step) => window.Desk.Now.Usable.All(own => step.Shown.Contains(own.Name)) ? null
        : Say.Way("key", step.Shown.IsEmpty ? T("It knows one of my keys") : T("It knows another one of my keys"), T("Try that key without a password"), () => Choose(step));

    /// <summary>An empty vault. The person makes the first key here and goes on where they were.</summary>
    private void Offer(NoKeyFits step)
    {
        panel.Title = T("You have no key yet");
        panel.Detail = step.Login + "@" + step.Address;
        panel.Body = new Stack(
            Words.Body(T("A key opens this server without a password, from now on. Its secret half stays in your vault. The server gets the public half.")),
            Say.Way("importFile", T("Take in a key file that I have…"), T("It stays where it is"), async () =>
            {
                if (FileChoice.OpenFiles("keys", MainWindow.KeyFiles, T("Choose your key files")) is not { Count: > 0 } files) return;
                window.Open(KeyPanels.TakeIn(window, await window.Desk.Look(files), panel, () => Show(step)));
            }));
        panel.SetCommands(Cancel, new Command(T("Make a key"), () => { window.Open(KeyPanels.New(window, panel, _ => PutThere(step))); }));
    }

    /// <summary>Somebody else puts the key there.</summary>
    private void ByHand(NoKeyFits step, string chosen, string name)
    {
        panel.Title = T("Let somebody else put it there");
        panel.Detail = step.Login + "@" + step.Address;
        var key = KeyPicker.ForServer(window);
        key.Choose(chosen);
        var steps = new ContentControl { Focusable = false };
        void Fill() => steps.Content = new Instructions()
            .Add(T("Send this line to whoever looks after the server"), T("It is public, so a message or an email is fine."), window.Desk.PublicLine(key.Chosen!.Value), T("Line with the public key"))
            .Add(T("They add it to the keys of {0}", step.Login), T("On most servers that is the file ~/.ssh/authorized_keys."))
            .Add(T("Press Connect beside {0} in your list", name), T("When they say that the key is there."));
        key.Changed += _ => Fill();
        Fill();
        panel.Body = new Stack(step.TakesPassword ? null! : Words.Body(T("This server takes no passwords.")), new Field(T("_Key"), key), steps, step.TakesPassword ? null! : Another(step)!);
        panel.SetCommands(step.TakesPassword ? new Command(T("Back"), () => PutThere(step)) : Cancel, new Command(T("Keep it in my list"), () =>
        {
            visit.KeepForLater(key.Chosen!.Value, name);
            window.Finish(T("{0} is in your list", name), T("Press Connect when your key is there."), outcome: Outcome.Information);
        }));
    }

    private void Show(OpensMore step)
    {
        panel.Title = T("This key would open more");
        panel.Detail = step.Login + "@" + step.Address;
        panel.Body = new Stack(
            Words.Body(T("{0} is an administrator on this Windows server, and all its administrators share one list of keys. The key {1} would open the account of each of them, not only yours.", step.Login, step.Key)),
            Words.Body(T("Nothing was changed on the server yet.")));
        panel.SetCommands(Cancel, new Command(T("Put the key there anyway"), () => { Wait(T("Putting the key there")); return Follow(visit.PutKeyForAll(stop.Token)); }) { IsDeliberate = true });
    }

    private void Show(OtherServerKey step)
    {
        panel.Title = T("Another server key");
        panel.Detail = $"{step.Place.Name}, {step.Place.Who}";
        var pasted = new ServerKeyField(step.Now, visit, T("We compare it with every key that the server has."), stop.Token);
        var mine = Choice.Tick(T("I installed this server again myself"), T("Have its password ready. It no longer knows your key."));
        var trust = new Command(T("Trust the new key"), () => { Wait(T("Looking for the key that fits")); return Follow(visit.Trust(pasted.Same ?? step.Now, stop.Token)); }) { IsDeliberate = true };
        void Look() => trust.Off = pasted.Hold ?? (pasted.Same is not null || mine.IsChecked == true ? null : T("Compare the key first, or say that you installed the server again."));
        pasted.Changed += Look;
        Say.Hear(mine, Look);
        Look();
        panel.Body = new Stack(
            Words.Body(T("Every server has a key that proves who it is. This one shows another key than before, so we sent nothing. After a new installation that is normal. Otherwise somebody may be pretending to be it. Ask whoever looks after it.")),
            new FingerprintComparison(T("{0}, since {1}", step.Before.Kind, Lang.Date(step.Since)), step.Before.Value, T("{0}, now", step.Now.Kind), step.Now.Value),
            pasted.View, mine);
        panel.SetCommands(new Command(T("Don't connect"), window.ClosePanel), trust);
    }

    private void Fail(string title, string why, string details, string advice)
    {
        panel.Title = title;
        panel.Detail = "";
        // Whoever adds a server before it is there, or in another network, types it only once.
        var keep = advice.Length == 0 || visit.NewName is not { Length: > 0 } name ? null : Say.Way("server", T("Keep it in my list"), T("As {0}. Connect to it when it answers", name), () =>
        {
            visit.KeepForLater("", name);
            window.Finish(T("{0} is in your list", name), T("Press Connect when it answers. Its name and its way stand in its details."), outcome: Outcome.Information);
        });
        panel.Body = new Stack(new Notice { Outcome = Outcome.Failure, Message = why, Details = details }, advice.Length > 0 ? Words.Body(advice) : null!, keep!);
        panel.SetCommands(new Command(T("Close"), window.ClosePanel), new Command(T("Try again"), () => { Wait(T("Connecting")); return Follow(visit.Go(stop.Token)); }));
    }
}
