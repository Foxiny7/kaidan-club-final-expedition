using System;
using System.Collections.Generic;
using HakoOnna.Localization;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace HakoOnna.Multiplayer
{
    // The menus (Docs/HakoOnna_UI_Proposal.md 3, 5.4 and 8.5) in UI Toolkit: the main menu and its pages, the room before
    // a match, the pause menu during one, the settings and the notices. Pages are built here in code with every word
    // from the language table (GameText) and styled by Resources/HakoMenu.uss. Mouse and keyboard both work: ↑ ↓ (W S)
    // choose, ← → (A D) change a setting or move between seats, Enter takes it, Esc goes back.
    // Nothing here decides the game: rooms and matches are LocalSession's, settings GameSettings'. The quick test
    // launches (-hakoMode) get only the pause menu; their panel at the top left (LocalSession.OnGUI) stays.
    [DefaultExecutionOrder(-200)]   // the open menu reads Esc before the pawns do
    internal sealed partial class GameMenu : MonoBehaviour
    {
        private const string StyleResource = "HakoMenu";
        private const string ThemeResource = "HakoMenuTheme";
        private const string ErodeResource = "HakoMenuErode";
        private const string PrefsPrefix = "HakoOnna.Menu.";
        // The camcorder's date in the corner (UI proposal 3.2: late 1990s, an autumn night). 【占位】 the date itself.
        // Plain spaces: Share Tech Mono has no ideographic one.
        private const string CamcorderDate = "’98 10 24  23:47";

        internal static GameMenu Current { get; private set; }

        // A page is up: the pawns read no input, the HUDs drawn with OnGUI (which would land on top) stay away and the
        // cursor stays free.
        internal static bool Open => Current && Current.stack.Count > 0;

        // Esc is the menu's this frame: a page is up, or one just opened or closed.
        internal static bool TakesEscape => Current && (Current.stack.Count > 0 || Current.escapeFrame == Time.frameCount);

        // Esc during a match (the pawns call it): the pause menu over the game. `resume` runs when the player goes back
        // to the game; without one the cursor goes back to how it was. Without a menu (batch mode) the cursor is freed.
        internal static void Pause(Action resume = null)
        {
            var was = UnityEngine.Cursor.lockState;
            FreeCursor();
            if (Current && Current.ready)
                Current.OpenPause(resume ?? (() => LockCursor(was)));
        }

        internal static void Create(LocalSession session, bool quickLaunch)
        {
            if (Current) return;
            var holder = new GameObject("GameMenu");
            holder.SetActive(false);
            // The document first: it makes its root when enabled, and the menu's own OnEnable adds to that root.
            var document = holder.AddComponent<UIDocument>();
            var menu = holder.AddComponent<GameMenu>();
            menu.document = document;
            menu.session = session;
            menu.quick = quickLaunch;
            menu.Build();
            holder.SetActive(true);
        }

        private enum PageId { Loading, Main, Host, Join, Connecting, Lobby, Settings, Brightness, Credits, Pause, Dialog, MapSettings, Sound, Create, Rooms, Notes }

        private sealed class Item
        {
            internal VisualElement element;
            internal Action activate;     // Enter, a click
            internal Action<int> adjust;  // ← → : a setting, the seats
            internal TextField field;     // typed into: choosing it with the keys gives it the keyboard
            internal bool line;           // underlined (rows) rather than circled (words)
        }

        private sealed class Page
        {
            internal PageId id;
            internal VisualElement root;
            internal readonly List<Item> items = new List<Item>();
            internal int selected;
            internal Action back;         // Esc; null = close this page
            internal Action shown;        // each time it comes to the top
            internal Action hidden;       // each time it leaves the top
            internal Action update;       // each frame on top
            internal readonly List<Action> refresh = new List<Action>();   // values shown, set again each frame on top
            internal bool overGame;       // over the match (dimmed) instead of over the gate
        }

        private LocalSession session;
        private bool quick, ready, matchBegun;
        private UIDocument document;
        private VisualElement root, shade, dim, pageLayer, tagLayer, vignette, grain, chosen;
        private Label date, version;
        private readonly Dictionary<PageId, Page> pages = new Dictionary<PageId, Page>();
        private readonly List<PageId> stack = new List<PageId>();
        private readonly List<KeyValuePair<TextElement, Func<string>>> texts = new List<KeyValuePair<TextElement, Func<string>>>();
        private int escapeFrame = -1, resumeFrame = -1;
        private Action resume, resuming;
        private MenuStage stage;
        private Texture2D shadeTexture, vignetteTexture, grainTexture;
        private Material erodeMaterial;
        private FilterFunctionDefinition erodeDefinition;
        private const float GrainSeconds = .5f, GrainPeak = .09f;
        private float grainAt, grainLevel;
        private string loadingKey = "menu.loading";

        private Page TopPage => stack.Count > 0 ? pages[stack[stack.Count - 1]] : null;
        private PageId? Base => stack.Count > 0 ? stack[0] : (PageId?)null;

        // ---- Building ----

        private void Build()
        {
            Current = this;
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = "HakoMenuPanel";
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>(ThemeResource);
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 1f;
            settings.sortingOrder = 100;
            document.panelSettings = settings;

            root = new VisualElement { name = "HakoMenu", pickingMode = PickingMode.Ignore };
            root.AddToClassList("hako-root");
            var style = Resources.Load<StyleSheet>(StyleResource);
            if (style) root.styleSheets.Add(style);
            else Debug.LogWarning("[GameMenu] Resources/" + StyleResource + ".uss is missing.");

            shade = Layer("hako-shade");
            shadeTexture = ShadeTexture();
            shade.style.backgroundImage = new StyleBackground(shadeTexture);
            dim = Layer("hako-dim");
            vignette = Layer("hako-vignette");
            vignetteTexture = VignetteTexture();
            vignette.style.backgroundImage = new StyleBackground(vignetteTexture);
            tagLayer = Layer("hako-tags");
            date = new Label(CamcorderDate) { pickingMode = PickingMode.Ignore };
            date.AddToClassList("hako-date");
            root.Add(date);
            version = new Label { pickingMode = PickingMode.Ignore };
            version.AddToClassList("hako-version");
            Bind(version, () => GameText.Get("menu.version", Application.version));
            root.Add(version);
            pageLayer = Layer("hako-pages");
            BuildErode();
            grain = Layer("hako-grain");
            grainTexture = GrainTexture();
            grain.style.backgroundImage = new StyleBackground(grainTexture);
            grain.style.backgroundRepeat = new BackgroundRepeat(Repeat.Repeat, Repeat.Repeat);
            grain.style.backgroundSize = new BackgroundSize(grainTexture.width, grainTexture.height);

            BuildLoading();
            BuildMain();
            BuildHost();
            BuildJoin();
            BuildConnecting();
            BuildCreate();        // GameMenu.Rooms.cs
            BuildRooms();
            BuildCredits();
            BuildNotes();         // GameMenu.Notes.cs
            BuildLobby();
            BuildSettings();
            BuildBrightness();
            BuildMapSettings();   // GameMenu.Map.cs
            BuildSound();         // GameMenu.Sound.cs
            BuildPause();
            BuildDialog();

            GameText.Changed += Retext;
            if (!quick)
            {
                BeginUpdateCheck();   // GameMenu.Updater.cs
                Push(PageId.Loading);
            }
            else ShowTop();
        }

        private void OnEnable() => Attach();

        private void Start() => Attach();

        // The document makes its root when it is enabled; ours goes inside it.
        private void Attach()
        {
            if (document && root != null && root.parent == null && document.rootVisualElement != null)
                document.rootVisualElement.Add(root);
        }

        private VisualElement Layer(string className)
        {
            var layer = new VisualElement { pickingMode = PickingMode.Ignore };
            layer.AddToClassList("hako-layer");
            layer.AddToClassList(className);
            root.Add(layer);
            return layer;
        }

        // The dark band behind the menu on the left third, fading out towards the middle (UI proposal 3.1).
        private static Texture2D ShadeTexture()
        {
            var texture = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "HakoMenuShade" };
            for (int x = 0; x < texture.width; x++)
            {
                float t = x / (texture.width - 1f);
                float a = .9f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.25f, 1f, t)));
                texture.SetPixel(x, 0, new Color(.004f, .005f, .008f, a));
            }
            texture.Apply(false, true);
            return texture;
        }

        // Darker towards the corners, as through an old lens.
        private static Texture2D VignetteTexture()
        {
            const int Size = 128;
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "HakoMenuVignette" };
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float r = new Vector2(x / (Size - 1f) - .5f, y / (Size - 1f) - .5f).magnitude * 2f;
                    texture.SetPixel(x, y, new Color(0f, 0f, 0f, .62f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.62f, 1.42f, r))));
                }
            texture.Apply(false, true);
            return texture;
        }

        // Fine noise, tiled over the picture and moved about a dozen times a second (Grain).
        private static Texture2D GrainTexture()
        {
            const int Size = 256;
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
                { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point, name = "HakoMenuGrain" };
            var random = new System.Random(1998);
            var pixels = new Color32[Size * Size];
            for (int i = 0; i < pixels.Length; i++)
            {
                byte v = (byte)random.Next(256);
                pixels[i] = new Color32(v, v, v, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        // Only for a moment as a page comes up (user 2026-12-01: not all the time): there at once, gone in half a
        // second, like a tape finding its picture.
        private void Grain()
        {
            if (grainLevel <= 0f) return;
            grainLevel = Mathf.Max(0f, grainLevel - Time.unscaledDeltaTime / GrainSeconds);
            grain.style.opacity = GrainPeak * grainLevel;
            vignette.style.opacity = grainLevel;
            if (grainLevel <= 0f)
            {
                vignette.style.display = grain.style.display = DisplayStyle.None;
                return;
            }
            if (Time.unscaledTime < grainAt) return;
            grainAt = Time.unscaledTime + .08f;
            grain.style.backgroundPositionX = new BackgroundPosition(BackgroundPositionKeyword.Left, -UnityEngine.Random.Range(0, 256));
            grain.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Top, -UnityEngine.Random.Range(0, 256));
        }

        // ---- Worn words (UI proposal 11.7) ----

        // A big word that something has been eating: the title, a heading, a word to choose.
        private sealed class Worn
        {
            internal VisualElement element, page;
            internal float amount = WornAmount;
            internal float rest = WornAmount;   // how worn when left alone
            internal float scale;               // size of the bites; 0 = from the element's font size
            internal bool printsIn;             // the logo: gone when its page comes up, printed in over half a second,
            internal bool shown;                // and now and then it skips like old film (more is lost for a moment)
            internal float skipAt, skipUntil;
        }

        private readonly List<Worn> worn = new List<Worn>();
        // How worn a word is when not chosen (1 = as much as the shader takes): less, so thin Latin letters hold.
        private const float WornAmount = .72f;
        private const float LogoWorn = .55f, LogoGone = 2.3f, LogoSkip = .35f;

        // A UI Toolkit filter on each of them: the element is drawn into a picture, and HakoMenuErode.shader takes
        // patches out of it.
        private void BuildErode()
        {
            var shader = Resources.Load<Shader>(ErodeResource);
            if (!shader || !shader.isSupported)
            {
                Debug.LogWarning("[GameMenu] Resources/" + ErodeResource + ".shader is missing or unsupported: the words stay whole.");
                return;
            }
            erodeMaterial = new Material(shader) { name = "HakoMenuErode" };
            erodeDefinition = ScriptableObject.CreateInstance<FilterFunctionDefinition>();
            erodeDefinition.filterName = "hako-erode";
            erodeDefinition.parameters = new[]
            {
                new FilterParameterDeclaration { name = "phase", interpolationDefaultValue = new FilterParameter(0f) },
                new FilterParameterDeclaration { name = "amount", interpolationDefaultValue = new FilterParameter(1f) },
                new FilterParameterDeclaration { name = "seed", interpolationDefaultValue = new FilterParameter(0f) },
                new FilterParameterDeclaration { name = "scale", interpolationDefaultValue = new FilterParameter(1f) }
            };
            erodeDefinition.passes = new[]
            {
                new PostProcessingPass
                {
                    material = erodeMaterial,
                    passIndex = 0,
                    parameterBindings = new[]
                    {
                        new ParameterBinding { index = 0, name = "_Phase" },
                        new ParameterBinding { index = 1, name = "_Amount" },
                        new ParameterBinding { index = 2, name = "_Seed" },
                        new ParameterBinding { index = 3, name = "_Scale" }
                    }
                }
            };
        }

        private T Wear<T>(T element) where T : VisualElement
        {
            worn.Add(new Worn { element = element });
            return element;
        }

        // The logo (UI proposal 11.9): a picture, so its bites are given a size; it prints in and skips.
        private void WearLogo(VisualElement element)
        {
            worn.Add(new Worn { element = element, rest = LogoWorn, amount = LogoGone, scale = 1f, printsIn = true });
        }

        // Every frame a page is up: the worn words of the pages on show get the time, and the chosen one heals
        // (the others wear away again when the choice moves on).
        private void Erode(bool on)
        {
            if (!erodeDefinition || !on) return;
            // Before the house is in (the update's notice over the loading page) the filter draws nothing: the words
            // stay whole until then.
            if (!ready)
            {
                foreach (var word in worn) word.element.style.filter = StyleKeyword.Null;
                return;
            }
            // A frame can be very long right after the house has loaded: counted as a thirtieth of a second at most,
            // or the logo would have printed itself in during that one frame.
            float phase = Time.unscaledTime % 3600f, step = Mathf.Min(Time.unscaledDeltaTime, 1f / 30f) / .3f;
            for (int i = 0; i < worn.Count; i++)
            {
                var word = worn[i];
                if (word.page == null)
                    for (var up = word.element.parent; up != null && word.page == null; up = up.parent)
                        if (up.ClassListContains("hako-page")) word.page = up;
                if (word.page == null || word.page.resolvedStyle.display == DisplayStyle.None)
                {
                    word.shown = false;
                    continue;
                }
                float now = Time.unscaledTime;
                if (word.printsIn && !word.shown)
                {
                    word.amount = LogoGone;
                    word.skipAt = now + UnityEngine.Random.Range(9f, 16f);
                }
                word.shown = true;
                float target = word.element == chosen ? 0f : word.rest;
                if (word.printsIn && now > word.skipAt)
                {
                    word.skipUntil = now + .1f;
                    word.skipAt = now + UnityEngine.Random.Range(9f, 16f);
                }
                // Printing in takes its time (about .8 s); everything else follows in a third of a second.
                word.amount = Mathf.MoveTowards(word.amount, target, word.amount > 1f ? step * .55f : step);
                float amount = word.amount + (now < word.skipUntil ? LogoSkip : 0f);
                var function = new FilterFunction(erodeDefinition);
                function.AddParameter(new FilterParameter(phase));
                function.AddParameter(new FilterParameter(amount));
                function.AddParameter(new FilterParameter(1.7f + i * 7.31f));
                // The bites follow the size of the letters (124 is the title's).
                float letters = word.element.resolvedStyle.fontSize;
                function.AddParameter(new FilterParameter(word.scale > 0f ? word.scale
                    : Mathf.Clamp(letters > 0f ? letters / 124f : 1f, .25f, 1.5f)));
                word.element.style.filter = new List<FilterFunction> { function };
            }
        }

        private Page NewPage(PageId id, string className, bool overGame = false)
        {
            var page = new Page { id = id, root = new VisualElement(), overGame = overGame };
            page.root.AddToClassList("hako-page");
            page.root.AddToClassList(className);
            page.root.style.display = DisplayStyle.None;
            page.root.pickingMode = PickingMode.Ignore;
            pageLayer.Add(page.root);
            pages[id] = page;
            return page;
        }

        // A label whose text follows the language.
        private Label Text(VisualElement parent, string key, string className = null)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            if (className != null) label.AddToClassList(className);
            Bind(label, () => GameText.Get(key));
            parent.Add(label);
            if (className == "hako-heading" || className == "hako-title-main" || className == "hako-title-top") Wear(label);
            return label;
        }

        private Label Plain(VisualElement parent, string className)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.AddToClassList(className);
            parent.Add(label);
            if (className == "hako-heading") Wear(label);
            return label;
        }

        private static VisualElement Box(VisualElement parent, string className)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.AddToClassList(className);
            parent.Add(box);
            return box;
        }

        private void Bind(TextElement element, Func<string> text)
        {
            texts.Add(new KeyValuePair<TextElement, Func<string>>(element, text));
            element.text = text();
        }

        private void Retext()
        {
            foreach (var pair in texts) pair.Key.text = pair.Value();
        }

        // A word to choose (a menu entry, a button): circled in red when chosen.
        private Item Word(Page page, VisualElement parent, string key, Action activate, string className = "hako-word")
        {
            var label = new Label();
            label.AddToClassList(className);
            Bind(label, () => GameText.Get(key));
            parent.Add(label);
            Wear(label);
            return Hook(page, new Item { element = label, activate = activate });
        }

        private Item Hook(Page page, Item item)
        {
            int index = page.items.Count;
            page.items.Add(item);
            item.element.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (TopPage == page && item.element.enabledInHierarchy) Select(page, index, false);
            });
            if (item.field != null)
                item.field.RegisterCallback<FocusInEvent>(_ =>
                {
                    if (TopPage == page) Select(page, index, false);
                });
            else if (item.activate != null)
                item.element.RegisterCallback<ClickEvent>(evt =>
                {
                    if (TopPage != page || !item.element.enabledInHierarchy || evt.button != 0) return;
                    Select(page, index, false);
                    UiSound.Play(UiSound.Cue.Confirm);
                    item.activate();
                });
            return item;
        }

        // ---- The stack of pages ----

        private void Push(PageId id)
        {
            var below = TopPage;
            if (below != null) below.hidden?.Invoke();
            stack.Add(id);
            var page = pages[id];
            page.selected = FirstEnabled(page, 0);
            ShowTop();
            page.shown?.Invoke();
        }

        private void Pop()
        {
            if (stack.Count == 0) return;
            var page = TopPage;
            stack.RemoveAt(stack.Count - 1);
            page.hidden?.Invoke();
            ShowTop();
            TopPage?.shown?.Invoke();
            if (stack.Count == 0) Resume();
        }

        // Everything closes; then `first` opens, if given.
        private void Reset(PageId? first = null)
        {
            var top = TopPage;
            stack.Clear();
            top?.hidden?.Invoke();
            resume = null;
            if (first.HasValue) Push(first.Value);
            else ShowTop();
        }

        // Back to the game. The pawn gets the mouse back on the next frame (Update), so the key that closed the menu
        // (Space, Enter) does nothing in the game as well.
        private void Resume()
        {
            resuming = resume;
            resume = null;
            resumeFrame = Time.frameCount;
        }

        private void ShowTop()
        {
            var top = TopPage;
            // A notice stays over the page it was opened on.
            var under = top != null && top.id == PageId.Dialog && stack.Count > 1 ? pages[stack[stack.Count - 2]] : null;
            foreach (var page in pages.Values)
                page.root.style.display = page == top || page == under ? DisplayStyle.Flex : DisplayStyle.None;
            if (top != null) top.root.BringToFront();
            bool any = top != null;
            var behind = under ?? top;
            bool overGame = behind != null && (behind.overGame || behind.id == PageId.Loading || !stage);
            // The brightness marks are drawn by the camera: nothing of the menu may darken them.
            bool clear = behind != null && behind.id == PageId.Brightness;
            root.style.display = any ? DisplayStyle.Flex : DisplayStyle.None;
            shade.style.display = any && !overGame && !clear ? DisplayStyle.Flex : DisplayStyle.None;
            dim.style.display = any && !clear && (overGame || top.id == PageId.Dialog) ? DisplayStyle.Flex : DisplayStyle.None;
            dim.EnableInClassList("hako-dim--black", behind != null && behind.id == PageId.Loading);
            grainLevel = any && !clear ? 1f : 0f;
            grain.style.opacity = GrainPeak * grainLevel;
            vignette.style.opacity = grainLevel;
            vignette.style.display = grain.style.display = grainLevel > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            bool atGate = any && !overGame && stage;
            date.style.display = atGate ? DisplayStyle.Flex : DisplayStyle.None;
            version.style.display = atGate && behind.id == PageId.Main ? DisplayStyle.Flex : DisplayStyle.None;
            // The names over their heads only with the room itself on top: a notice box would show them through.
            tagLayer.style.display = top != null && top.id == PageId.Lobby ? DisplayStyle.Flex : DisplayStyle.None;
            if (any) FreeCursor();
        }

        private void Back()
        {
            var page = TopPage;
            if (page == null) return;
            if (page.back != null) page.back();
            else Pop();
        }

        // ---- Choosing with the keys and the mouse ----

        private static int FirstEnabled(Page page, int from)
        {
            for (int i = 0; i < page.items.Count; i++)
            {
                int at = (from + i) % page.items.Count;
                if (page.items[at].element.enabledSelf) return at;
            }
            return page.items.Count > 0 ? 0 : -1;
        }

        private void Select(Page page, int index, bool fromKeys)
        {
            if (index < 0 || index >= page.items.Count) return;
            var before = page.selected >= 0 && page.selected < page.items.Count ? page.items[page.selected] : null;
            if (fromKeys && before != null && before.field != null && before != page.items[index]) before.field.Blur();
            if (page.selected != index && page == TopPage) UiSound.Play(UiSound.Cue.Move);
            page.selected = index;
            var now = page.items[index];
            if (fromKeys && now.field != null) now.field.Focus();
        }

        private void Move(Page page, int step)
        {
            int count = page.items.Count;
            if (count == 0) return;
            int at = page.selected < 0 ? (step > 0 ? -1 : count) : page.selected;
            for (int i = 0; i < count; i++)
            {
                at = (at + step + count) % count;
                if (page.items[at].element.enabledSelf)
                {
                    Select(page, at, true);
                    return;
                }
            }
        }

        private static Item Chosen(Page page) =>
            page.selected >= 0 && page.selected < page.items.Count && page.items[page.selected].element.enabledSelf
                ? page.items[page.selected] : null;

        private bool Typing()
        {
            var focused = root.panel?.focusController?.focusedElement as VisualElement;
            return focused != null && (focused is TextField || focused.GetFirstAncestorOfType<TextField>() != null);
        }

        private void Update()
        {
            if (resuming != null && Time.frameCount > resumeFrame)
            {
                var action = resuming;
                resuming = null;
                if (stack.Count == 0) action();
            }
            TickUpdater();
            Sync();
            if (stack.Count == 0) return;
            FreeCursor();
            var page = TopPage;
            foreach (var refresh in page.refresh) refresh();
            page.update?.Invoke();
            if (page != TopPage) return;
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                bool typing = Typing();
                if (keyboard.escapeKey.wasPressedThisFrame && escapeFrame != Time.frameCount)
                {
                    escapeFrame = Time.frameCount;
                    UiSound.Play(UiSound.Cue.Back);
                    Back();
                }
                else if (keyboard.upArrowKey.wasPressedThisFrame || !typing && keyboard.wKey.wasPressedThisFrame) Move(page, -1);
                else if (keyboard.downArrowKey.wasPressedThisFrame || !typing && keyboard.sKey.wasPressedThisFrame) Move(page, 1);
                else if (!typing && (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame)) Adjust(page, -1);
                else if (!typing && (keyboard.rightArrowKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame)) Adjust(page, 1);
                else if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame ||
                         !typing && keyboard.spaceKey.wasPressedThisFrame)
                    Activate(page);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                else if (keyboard.f1Key.wasPressedThisFrame && Base == PageId.Main && stack.Count == 1) DeveloperPanel(true);
#endif
            }
        }

        private static void Adjust(Page page, int step)
        {
            var adjust = Chosen(page)?.adjust;
            if (adjust == null) return;
            UiSound.Play(UiSound.Cue.Move);
            adjust(step);
        }

        private static void Activate(Page page)
        {
            var activate = Chosen(page)?.activate;
            if (activate == null) return;
            UiSound.Play(UiSound.Cue.Confirm);
            activate();
        }

        private void LateUpdate()
        {
            var page = TopPage;
            var item = page != null ? Chosen(page) : null;
            // The chosen entry lies on a stain of blood (.hako-chosen in the style sheet soaks it in).
            if (item?.element != chosen)
            {
                chosen?.RemoveFromClassList("hako-chosen");
                chosen = item?.element;
                chosen?.AddToClassList("hako-chosen");
            }
            if (page != null) Grain();
            Erode(page != null);
            // The room has a framing of its own (its texts and seat list take both sides of the picture).
            if (stage) stage.Frame(stack.Contains(PageId.Lobby));
            if (page != null && page.id == PageId.Lobby || stack.Count > 1 && stack[stack.Count - 2] == PageId.Lobby)
                PlaceTags();
        }

        // What LocalSession did since the last frame: connected, the match began, the session is ending.
        private void Sync()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (developerPanel && Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame && !session.QuickRunning)
                DeveloperPanel(false);
#endif
            if (!ready || !session) return;
            if (session.Leaving)
            {
                if (Base != PageId.Loading)
                {
                    loadingKey = "menu.leaving";
                    Reset(PageId.Loading);
                }
                // The house loads again in a moment and the menu with it (and a take of its own).
                MenuMusic.End(.25f);
                return;
            }
            if (!quick && session.QuickRunning)
            {
                // The developers' panel started a quick session: from here on this run behaves like a quick launch.
                quick = true;
                MenuMusic.End(.5f);
                EndStage();
                Reset();
                return;
            }
            if (quick || !session.InRoom) return;
            var room = session.Room;
            if (room != null && room.Started)
            {
                if (!matchBegun)
                {
                    // The gate intro first, if the server runs one (GameMenu.Intro.cs); a client waits a moment for it.
                    if (WaitingForIntro()) return;
                    matchBegun = true;
                    // Gone before the intro's car door shuts (GateIntro, at .9 s).
                    MenuMusic.End(.8f);
                    if (!BeginIntro()) EndStage();
                    Reset();
                }
                return;
            }
            if (Base == PageId.Connecting && session.Connected && room != null)
                Reset(PageId.Lobby);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private bool developerPanel;

        // F1 on the main menu: the developers' panel (quick host / join, playing her, the solo grab test) over the
        // gate; F1 again brings the menu back.
        private void DeveloperPanel(bool on)
        {
            developerPanel = on;
            session.DebugPanel = on;
            if (on) Reset();
            else Reset(PageId.Main);
        }
#endif

        // ---- Called by LocalSession ----

        // The house has loaded: the stage outside the gate and the main menu, with what sent the player back, if anything.
        internal void HouseReady()
        {
            // The update at launch decides first (GameMenu.Updater.cs).
            if (HoldForUpdate()) return;
            ready = true;
            if (quick)
            {
                Reset();
                return;
            }
            stage = MenuStage.Create(session);
            MenuMusic.Begin();
            Reset(PageId.Main);
            // Back into the room after its match (LocalSession.Again.cs): the room page, or the connecting page first.
            if (session.ComeBackNow(out bool hosting))
            {
                if (hosting) Reset(PageId.Lobby);
                else
                {
                    connectingKey = "menu.returning";
                    connectingTo = "";
                    Reset(PageId.Connecting);
                }
                return;
            }
            ShowNewNotes();   // this release's update notes, the first time (GameMenu.Notes.cs)
            var notice = LocalSession.TakeNotice();
            // A lost connection with the match still running: the notice offers the way back (GameMenu.Rejoin.cs).
            if (!string.IsNullOrEmpty(notice) && !OfferRejoin(notice)) Notice(notice);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var shots = LocalSession.Argument("-hakoMenuShot");
            if (shots.Length > 0) StartCoroutine(Shots(shots));
            var introShots = LocalSession.Argument("-hakoIntroShot");
            if (introShots.Length > 0) StartCoroutine(IntroShots(introShots));
            var roomShots = LocalSession.Argument("-hakoRoomShot");
            if (roomShots.Length > 0) StartCoroutine(RoomShots(roomShots));   // GameMenu.RoomShots.cs
            var notesShots = LocalSession.Argument("-hakoNotesShot");
            if (notesShots.Length > 0) StartCoroutine(NotesShots(notesShots));   // GameMenu.Notes.cs
#endif
        }

        private void EndStage()
        {
            if (stage) stage.End();
            stage = null;
            foreach (var tag in tags) tag.RemoveFromHierarchy();
            tags.Clear();
        }

        // ---- Notices ----

        private Page dialog;
        private Label dialogText;
        private VisualElement dialogButtons;

        private void BuildDialog()
        {
            dialog = NewPage(PageId.Dialog, "hako-dialog-page");
            var box = Box(dialog.root, "hako-dialog");
            box.pickingMode = PickingMode.Position;
            dialogText = Plain(box, "hako-dialog-text");
            dialogButtons = Box(box, "hako-dialog-buttons");
        }

        // A message with buttons (table keys and what each does; the last one is also Esc).
        private void ShowDialog(string text, params (string key, Action action)[] buttons)
        {
            if (TopPage == dialog) Pop();
            dialogText.text = text;
            UiSound.Play(UiSound.Cue.Notice);
            dialogButtons.Clear();
            dialog.items.Clear();
            foreach (var (key, action) in buttons)
            {
                var act = action;
                Word(dialog, dialogButtons, key, () =>
                {
                    if (TopPage == dialog) Pop();
                    act?.Invoke();
                }, "hako-word");
            }
            var last = buttons.Length > 0 ? buttons[buttons.Length - 1].action : null;
            dialog.back = () =>
            {
                Pop();
                last?.Invoke();
            };
            Push(PageId.Dialog);
        }

        private void Notice(string key) => ShowDialog(GameText.TryGet(key, out var text) ? text : key, ("dialog.ok", (Action)null));

        // ---- The cursor ----

        private static void FreeCursor()
        {
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;
        }

        private static void LockCursor(CursorLockMode mode)
        {
            UnityEngine.Cursor.lockState = mode;
            UnityEngine.Cursor.visible = mode != CursorLockMode.Locked;
        }

        private void OnDestroy()
        {
            GameText.Changed -= Retext;
            if (Current == this) Current = null;
            if (shadeTexture) Destroy(shadeTexture);
            if (vignetteTexture) Destroy(vignetteTexture);
            if (grainTexture) Destroy(grainTexture);
            if (erodeMaterial) Destroy(erodeMaterial);
            if (erodeDefinition) Destroy(erodeDefinition);
            CloseBrowser();   // the room list's socket (GameMenu.Rooms.cs)
            EndStage();
            if (document && document.panelSettings) Destroy(document.panelSettings);
        }

        // The local player's pawn, if they have one.
        private static NetworkObject LocalPawn()
        {
            var manager = NetworkManager.Singleton;
            return manager != null && manager.IsListening && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
        }
    }
}
