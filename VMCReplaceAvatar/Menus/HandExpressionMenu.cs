using static VMCReplaceAvatar.Menus.ExpressionNavigation;
using UnityEngine;
using UnityEngine.UI;
using VMC;
using VMCReplaceAvatar.Motion;
using CalibrateType = UnityMemoryMappedFile.PipeCommands.CalibrateType;

namespace VMCReplaceAvatar.Menus
{
    internal static class ExpressionNavigation
    {
        internal enum Section { Top, Expression, Calibration, LoadAvatar, Setting, MenuSize, HandAdjust,
            LeftHand, RightHand, LeftX, LeftY, LeftZ, RightX, RightY, RightZ,
            LeftRotation, RightRotation, LeftRX, LeftRY, LeftRZ, RightRX, RightRY, RightRZ }
        internal static readonly Section[] HandSections = { Section.HandAdjust, Section.LeftHand, Section.RightHand };
        internal static readonly Section[] LeftAxes = { Section.LeftX, Section.LeftY, Section.LeftZ, Section.LeftRotation };
        internal static readonly Section[] RightAxes = { Section.RightX, Section.RightY, Section.RightZ, Section.RightRotation };
        private static readonly Section[] LeftAngles = { Section.LeftRX, Section.LeftRY, Section.LeftRZ };
        private static readonly Section[] RightAngles = { Section.RightRX, Section.RightRY, Section.RightRZ };
        internal static bool IsRotation(Section section) => section >= Section.LeftRotation && section <= Section.RightRZ;
        internal static bool IsOffset(Section section) => (section >= Section.LeftX && section <= Section.RightZ) ||
            (section >= Section.LeftRX && section <= Section.RightRZ);
        internal static bool IsHandPage(Section section) => section == Section.LeftHand || section == Section.RightHand ||
            section == Section.LeftRotation || section == Section.RightRotation;
        internal static bool IsLeftPage(Section section) => section == Section.LeftHand ||
            (section >= Section.LeftX && section <= Section.LeftZ) || section == Section.LeftRotation ||
            (section >= Section.LeftRX && section <= Section.LeftRZ);
        internal static Section[] HandAxes(Section section) => IsRotation(section)
            ? (IsLeftPage(section) ? LeftAngles : RightAngles) : (IsLeftPage(section) ? LeftAxes : RightAxes);
        internal static Section HandParent(Section section)
        {
            if (IsRotation(section) && IsOffset(section))
                return IsLeftPage(section) ? Section.LeftRotation : Section.RightRotation;
            if (IsRotation(section) || IsOffset(section))
                return IsLeftPage(section) ? Section.LeftHand : Section.RightHand;
            return Section.HandAdjust;
        }
        internal static bool IsSettingsDial(Section section) => section == Section.MenuSize || IsOffset(section);
        internal static int DialSlot(Section section) => section == Section.MenuSize ? 0 : System.Array.IndexOf(HandAxes(section), section);
        internal static readonly Section[] TopSections =
            { Section.Expression, Section.Calibration, Section.LoadAvatar, Section.Setting };
        internal static readonly string[] TopLabels = { "Expression", "Calibration", "Load Avatar", "Setting" };
        internal static readonly string[] CalibrationLabels = { "I Pose", "T Pose" };
        internal const int PageSize = 6;

        internal static string[] HistoryLabels(string[] paths, int start)
        {
            int remaining = paths.Length - start;
            int count = System.Math.Min(PageSize, remaining);
            var names = new string[count + (remaining > count ? 1 : 0)];
            for (int i = 0; i < count; i++)
                names[i] = System.IO.Path.GetFileNameWithoutExtension(paths[start + i]);
            if (remaining > count) names[count] = "Next";
            return names;
        }
    }

    internal readonly struct ExpressionPage
    {
        internal const int Step = 7;
        internal const string More = "More…";
        internal readonly int Start, Count;
        internal readonly bool HasMore;

        internal ExpressionPage(int total, int start)
        {
            Start = total > 9 && start < total ? start : 0;
            int remaining = total - Start;
            HasMore = total > 9 && remaining > Step + 1;
            Count = HasMore ? Step + 1 : remaining;
        }

        internal bool IsMore(int slot) => HasMore && slot == Step;
        internal ImitatedExpressionsMenu.Control Control(ImitatedExpressionsMenu menu, int slot) =>
            menu == null || slot < 0 || slot >= Count || IsMore(slot) ? null : menu.controls[Start + slot];
    }

    internal sealed class HandExpressionMenu : MonoBehaviour
    {
        // Keep the parent page when opening a submenu or a puppet from More.
        private readonly System.Collections.Generic.Dictionary<ImitatedExpressionsMenu, int> pageStarts =
            new System.Collections.Generic.Dictionary<ImitatedExpressionsMenu, int>();
        private ExpressionPage drawnPage;

        internal ExpressionPage PageFor(ImitatedExpressionsMenu menu)
        {
            if (menu == null) return default;
            pageStarts.TryGetValue(menu, out int start);
            return new ExpressionPage(menu.controls.Count, start);
        }

        internal bool ActivateExpression(int slot)
        {
            if (!HasExpressions || descriptor.ActivePuppet != null) return false;
            var menu = descriptor.CurrentMenu;
            var view = PageFor(menu);
            if (slot < 0 || slot >= view.Count) return false;
            if (view.IsMore(slot))
            {
                pageStarts[menu] = view.Start + ExpressionPage.Step;
                return true;
            }

            int index = view.Start + slot;
            var controls = menu.controls;
            bool activated;
            if (index < ImitatedExpressionsMenu.MaxControls)
                activated = descriptor.Activate(index);
            else
            {
                // Activate only accepts indices 0..7. Present the original control
                // by reference for this synchronous call, preserving the parent menu.
                menu.controls = controls.GetRange(index, 1);
                try { activated = descriptor.Activate(0); }
                finally { menu.controls = controls; }
            }
            if (activated)
            {
                activatedIndex = index;
                if (descriptor.CurrentMenu != menu && descriptor.CurrentMenu != null)
                    pageStarts.Remove(descriptor.CurrentMenu);
            }
            return activated;
        }

        internal bool BackExpression()
        {
            if (!HasExpressions) return false;
            if (descriptor.ActivePuppet != null) return descriptor.Back();
            var menu = descriptor.CurrentMenu;
            int start = PageFor(menu).Start;
            if (start == 0) return descriptor.Back();
            pageStarts[menu] = start - ExpressionPage.Step;
            return true;
        }

        internal void CloseExpressions()
        {
            pageStarts.Clear();
            if (descriptor != null) descriptor.CloseMenu();
        }
        private float HoldSeconds => owner.HandMenuHoldSeconds;
        internal ImitatedDescriptor Expressions => HasExpressions ? descriptor : null;
        internal bool ShowingExpressions => side >= 0 && section == Section.Expression;

        internal void RefreshExpressionPage()
        {
            if (ShowingExpressions && HasExpressions) DrawPage();
        }

        internal void SetPanelPuppet(Vector2 value)
        {
            if (HasExpressions && descriptor.SetPuppet(value) && ShowingExpressions)
                puppetValue = value;
        }
        internal string ConfirmationLabel => owner.HandMenuConfirmOnTilt ? "Confirm\nFull tilt" : "Confirm\nTrigger";
        private Text locomotionLabel;
        private Text handAdjustLabel;
        private Text handDebugLabel;
        private Text confirmLabel;
        private Section section;
        private ReplaceAvatar owner;
        private int layer;
        private string[] labels;
        private string[] history;
        private int historyStart;
        private bool HasExpressions => descriptor != null && descriptor.isActiveAndEnabled
            && descriptor.IsInitialized && descriptor.CurrentMenu != null;
        private readonly float[] pressed = { -1f, -1f };
        private readonly Vector2[] axes = new Vector2[2];
        private readonly TiltConfirmation tilt = new TiltConfirmation();
        internal Vector2 StickPosition
        {
            get
            {
                int i = side >= 0 ? side : (axes[0].sqrMagnitude > axes[1].sqrMagnitude ? 0 : 1);
                return Vector2.ClampMagnitude(axes[i], 1f);
            }
        }
        private RawImage stickDot;
        internal const float StickDiameter = 248f;
        internal const float StickTravel = StickDiameter / 2f - 18f;
        private readonly Transform[] hands = new Transform[2];
        private ImitatedDescriptor descriptor;
        private SteamVR2Input input;
        private readonly Quaternion[] handAlignment = new Quaternion[2];
        private Transform controller;
        private SteamVRControllerPose steamPose => owner.ControllerPoses;
        private Transform mount;
        private float nextControllerLookup;
        private const float TipDistance = 0.08f;
        private const float ThumbClearance = 0.14f;
        private static readonly Quaternion ControllerTilt = Quaternion.AngleAxis(90f, Vector3.right);
        private static readonly Quaternion HandTilt = Quaternion.AngleAxis(30f, Vector3.right);
        private int side = -1;
        private Transform panel;
        private Texture2D disk;
        private Font font;
        private Text center;
        private RawImage[] slots;
        private int firstControl;
        private ImitatedExpressionsMenu page;
        private bool editing, armed;
        private Vector2 puppetValue;
        private RawImage cursor;
        private RadialDial dial;
        private Sprite dialSprite;
        private Image dialFill;
        private Text dialPercent;
        private float dialRadius;
        private int activatedIndex = -1;

        public void Bind(ReplaceAvatar plugin, Animator animator, ImitatedDescriptor target, int menuLayer)
        {
            Close();
            owner = plugin;
            layer = menuLayer;
            descriptor = target;
            pageStarts.Clear();
            hands[0] = animator?.GetBoneTransform(HumanBodyBones.LeftHand);
            hands[1] = animator?.GetBoneTransform(HumanBodyBones.RightHand);
            for (int i = 0; i < hands.Length; i++)
                handAlignment[i] = HandAlignment(animator, hands[i], i == 0);
        }

        // Bind once in wrist space so finger gestures cannot rotate the menu.
        private static Quaternion HandAlignment(Animator animator, Transform hand, bool left)
        {
            if (hand == null) return Quaternion.identity;
            var middle = animator.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            var index = animator.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
            var little = animator.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            var forward = middle != null ? middle.position - hand.position :
                index != null && little != null ? (index.position + little.position) * 0.5f - hand.position : Vector3.zero;
            forward = hand.InverseTransformDirection(forward);
            if (!ScaleSync.IsFinite(forward) || forward.sqrMagnitude < 1e-8f) return Quaternion.identity;
            if (index != null && little != null)
            {
                var across = hand.InverseTransformDirection(index.position - little.position);
                var up = Vector3.Cross(across, forward) * (left ? -1f : 1f);
                if (ScaleSync.IsFinite(up) && up.sqrMagnitude > 1e-12f)
                    return Quaternion.LookRotation(forward, up);
            }
            return Quaternion.FromToRotation(Vector3.forward, forward);
        }

        private void Disconnect()
        {
            if (input != null)
            {
                input.KeyDownEvent -= Down;
                input.KeyUpEvent -= Up;
                input.AxisChangedEvent -= Axis;
            }
            input = null;
            CancelMenuPresses();
            axes[0] = axes[1] = Vector2.zero;
            Close();
        }

        private void OnDisable() => Disconnect();

        private void OnDestroy()
        {
            if (dialSprite != null) Destroy(dialSprite);
            if (disk != null) Destroy(disk);
            if (font != null) Destroy(font);
        }

        private void Update()
        {
            if (owner == null)
            {
                if (input != null || side >= 0) Disconnect();
                return;
            }
            if (input != SteamVR2Input.Instance || input == null)
            {
                Disconnect();
                input = SteamVR2Input.Instance;
                if (input == null) return;
                input.KeyDownEvent += Down;
                input.KeyUpEvent += Up;
                input.AxisChangedEvent += Axis;
            }
            for (int i = 0; i < 2; i++)
            {
                if (pressed[i] >= 0 && Time.unscaledTime - pressed[i] >= HoldSeconds)
                    Toggle(i);
            }
        }

        private void Toggle(int i)
        {
            pressed[i] = -1;
            bool same = side == i;
            Close();
            if (same) return;
            section = Section.Top;
            controller = hands[i] == null ? FindController(i) : null;
            if (controller == null && hands[i] == null &&
                !steamPose.TryRead((i == 0) ^ input.handSwap, false, out _, out _)) return;
            side = i;
            DrawPage();
        }

        private Transform FindController(int i)
        {
            nextControllerLookup = Time.unscaledTime + 0.25f;
            var vr = OpenVRTrackerManager.Instance;
            var points = TrackingPointManager.Instance;
            if (vr != null && points != null && input != null)
            {
                vr.GetControllerSerial(out var left, out var right);
                var serial = ((i == 0) ^ input.handSwap) ? left : right;
                if (!string.IsNullOrEmpty(serial) && points.TryGetTrackingPoint(serial, out var point))
                    return point.TargetTransform;
            }
            return null;
        }

        internal void CancelMenuPresses() => pressed[0] = pressed[1] = -1f;

        internal void ResetTiltConfirmation() => tilt.Reset(side < 0 ? 0f : axes[side].sqrMagnitude);

        private static bool MenuButton(string name, bool useXA) =>
            name == "ClickMenu" || (useXA
                ? name == "ClickXbutton" || name == "ClickAbutton"
                : name == "ClickYbutton" || name == "ClickBbutton");

        private void Down(object sender, OVRKeyEventArgs e)
        {
            int i = e.IsLeft ? 0 : 1;
            if (MenuButton(e.Name, owner.HandMenuUseXA)) pressed[i] = Time.unscaledTime;
            if (i != side || e.Name != "ClickTrigger") return;
            int slot = Selection();
            if (owner.HandMenuConfirmOnTilt && !editing && slot >= 0) return;
            Confirm(slot);
        }

        private void Confirm(int slot)
        {
            int index = slot - firstControl;
            if (editing || index < 0) Back();
            else Activate(index);
        }

        private void Activate(int index)
        {
            switch (section)
            {
                case Section.Top:
                    if (index == 0 && !HasExpressions) return;
                    section = TopSections[index];
                    if (section == Section.LoadAvatar)
                    {
                        history = owner.AvatarHistory();
                        historyStart = 0;
                    }
                    break;
                case Section.Expression:
                    if (!ActivateExpression(index)) return;
                    break;
                case Section.Setting:
                    if (index == 0) section = Section.MenuSize;
                    else if (index == 1) owner.ToggleHandConfirmation();
                    else if (index == 2) owner.ToggleLocomotion();
                    else section = Section.HandAdjust;
                    break;
                case Section.HandAdjust:
                    section = owner.SelectHandAdjust(index);
                    break;
                case Section.LeftHand:
                case Section.RightHand:
                case Section.LeftRotation:
                case Section.RightRotation:
                    section = HandAxes(section)[index];
                    break;
                case Section.Calibration:
                    Close();
                    owner.StartCalibration(index == 0 ? CalibrateType.Ipose : CalibrateType.Tpose);
                    return;
                case Section.LoadAvatar:
                    if (index == PageSize)
                    {
                        historyStart += PageSize;
                        break;
                    }
                    string path = history[historyStart + index];
                    Close();
                    owner.SelectAvatar(path);
                    return;
            }
            DrawPage();
        }

        private void Up(object sender, OVRKeyEventArgs e)
        {
            int i = e.IsLeft ? 0 : 1;
            if (!MenuButton(e.Name, owner.HandMenuUseXA) || pressed[i] < 0) return;
            if (Time.unscaledTime - pressed[i] >= HoldSeconds)
            {
                Toggle(i);
                return;
            }
            pressed[i] = -1;
            if (side == i) Back();
        }

        private void Axis(object sender, OVRKeyEventArgs e)
        {
            if (e.Name != "PositionThumbStick" && e.Name != "PositionTrackpad") return;
            int i = e.IsLeft ? 0 : 1;
            axes[i] = e.Axis;
            if (i != side || editing || !owner.HandMenuConfirmOnTilt) return;
            if (!tilt.Push(axes[i].sqrMagnitude)) return;
            int slot = Selection();
            if (slot >= 0) Confirm(slot);
        }

        private void Back()
        {
            if (section == Section.Top) { Close(); return; }
            if (IsOffset(section) || IsHandPage(section))
                section = HandParent(section);
            else if (section == Section.MenuSize || section == Section.HandAdjust)
                section = Section.Setting;
            else if (section == Section.LoadAvatar && historyStart > 0)
                historyStart -= PageSize;
            else if (section != Section.Expression || !BackExpression())
                section = Section.Top;
            DrawPage();
        }

        private void Close()
        {
            if (side >= 0 && section == Section.Expression) CloseExpressions();
            side = -1;
            controller = null;
            ClearPanel();
        }

        private void ClearPanel()
        {
            if (owner != null) owner.FlushMenuSettings();
            confirmLabel = null;
            locomotionLabel = null;
            handAdjustLabel = null;
            handDebugLabel = null;
            stickDot = null;
            if (mount != null)
            {
                mount.gameObject.SetActive(false);
                Destroy(mount.gameObject);
                mount = null;
            }
            panel = null;
        }

        // Index zero starts at twelve o'clock, increasing clockwise.
        private int Selection()
        {
            var axis = axes[side];
            if (axis.sqrMagnitude < 0.16f || slots.Length == 0) return -1;
            float turns = Mathf.Atan2(axis.x, axis.y) / (2 * Mathf.PI);
            return (Mathf.RoundToInt(turns * slots.Length) + slots.Length) % slots.Length;
        }

        internal void RefreshMount(bool beforeRender = false)
        {
            if (side < 0 || mount == null || owner == null) return;
            var hand = hands[side];
            if (hand == null && input != null && owner.TryMenuControllerPose(side == 0, controller, beforeRender,
                out var position, out var rotation))
            {
                if (mount.parent != null) mount.SetParent(null, false);
                mount.localScale = Vector3.one;
                mount.SetPositionAndRotation(position, rotation);
                return;
            }

            // Keep Load Avatar accessible on the controller before a model is loaded.
            var anchor = hand != null ? hand : controller;
            if (anchor == null) return;
            var scale = anchor.lossyScale;
            if (!ScaleSync.IsUsable(scale) || !ScaleSync.IsFinite(anchor.position)) return;
            if (mount.parent != anchor) mount.SetParent(anchor, false);

            var origin = owner.MenuAnchorPosition(anchor.position, hand == null);
            if (!ScaleSync.IsFinite(origin)) return;
            mount.localPosition = origin.Equals(anchor.position)
                ? Vector3.zero : anchor.InverseTransformPoint(origin);
            mount.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);

            mount.localRotation = hand != null ? handAlignment[side] : Quaternion.identity;
        }

        private void LateUpdate()
        {
            if (side < 0) return;
            if (hands[side] == null && controller == null && Time.unscaledTime >= nextControllerLookup)
                controller = FindController(side);
            if ((controller == null && hands[side] == null &&
                (input == null || !steamPose.TryRead((side == 0) ^ input.handSwap, false, out _, out _))) ||
                (section == Section.Expression && !HasExpressions))
            {
                Close();
                return;
            }
            if (panel == null || (section == Section.Expression &&
                (descriptor.CurrentMenu != page || drawnPage.Start != PageFor(page).Start ||
                 editing != (descriptor.ActivePuppet != null))))
            {
                DrawPage();
                if (side < 0) return;
            }

            RefreshMount();
            if (stickDot != null)
                stickDot.rectTransform.anchoredPosition = StickPosition * StickTravel;
            panel.localScale = Vector3.one * (0.00032f * owner.HandMenuScale);
            if (confirmLabel != null)
                confirmLabel.text = ConfirmationLabel;
            if (locomotionLabel != null) locomotionLabel.text = owner.LocomotionLabel;
            if (handAdjustLabel != null) handAdjustLabel.text = owner.HandAdjustLabel;
            if (handDebugLabel != null) handDebugLabel.text = owner.HandDebugLabel;

            if (editing)
            {
                var axis = axes[side];
                // Ignore the direction used to enter the puppet until the stick returns.
                if (axis.sqrMagnitude < 0.04f) armed = true;
                bool sizing = IsSettingsDial(section);
                bool radial = sizing || descriptor.ActivePuppet.AxisCount == 1;
                if (radial)
                {
                    if (sizing) puppetValue.x = owner.ReadDial(section);
                    if (armed)
                    {
                        float value = dial.Update(puppetValue.x, axis.x, axis.y, snap: !sizing);
                        if (value != puppetValue.x)
                        {
                            puppetValue.x = value;
                            if (sizing) owner.WriteDial(section, value);
                            else descriptor.SetPuppet(puppetValue);
                        }
                    }
                    dialFill.fillAmount = puppetValue.x;
                    float angle = puppetValue.x * 2 * Mathf.PI;
                    cursor.rectTransform.anchoredPosition = dialFill.rectTransform.anchoredPosition
                        + new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * dialRadius;
                    dialPercent.text = owner.DialText(section, puppetValue.x);
                    UpdateSlotColors(-1);
                }
                else
                {
                    if (armed && axis.sqrMagnitude > 0.04f)
                    {
                        puppetValue = Vector2.ClampMagnitude(axis, 1);
                        descriptor.SetPuppet(puppetValue);
                    }
                    cursor.rectTransform.anchoredPosition = puppetValue * 230;
                }
                center.text = radial ? "" : puppetValue.ToString("F2");
                return;
            }
            int index = Selection();
            center.text = "";
            if (section == Section.LoadAvatar && history.Length == 0) center.text = "No history";
            if (section == Section.Top && index == 0 && !HasExpressions) center.text = "Unavailable";
            UpdateSlotColors(index);
        }

        private void UpdateSlotColors(int index)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                var control = drawnPage.Control(page, i - firstControl);
                bool fullTilt = confirmLabel != null && i == firstControl + 1 && owner.HandMenuConfirmOnTilt;
                bool adjusted = section == Section.HandAdjust && owner.HandOptionActive(i - firstControl);
                slots[i].color = (fullTilt || adjusted) && i != index ? new Color(0.02f, 0.55f, 0.4f) : SlotColor(control, i == index);
            }
        }

        internal Color SlotColor(ImitatedExpressionsMenu.Control control, bool selected)
        {
            if (selected) return new Color(0.95f, 0.38f, 0.04f);
            bool active = control?.type == ImitatedExpressionsMenu.Control.ControlType.Toggle
                && !string.IsNullOrEmpty(control.parameter?.name)
                && Mathf.Approximately(descriptor.GetParameter(control.parameter.name), control.value);
            return active ? new Color(0.02f, 0.55f, 0.4f) : new Color(0.15f, 0.2f, 0.29f);
        }

        private T Graphic<T>(Vector2 position, float width, float height) where T : Graphic
        {
            var obj = new GameObject(typeof(T).Name, typeof(RectTransform));
            obj.layer = layer;
            var graphic = obj.AddComponent<T>();
            graphic.raycastTarget = false;
            var rect = graphic.rectTransform;
            rect.SetParent(panel, false);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = position;
            return graphic;
        }

        private Text Label(Vector2 pos, string value, float width, float height)
        {
            var label = Graphic<Text>(pos, width, height);
            label.font = font;
            label.alignment = TextAnchor.MiddleCenter;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 10;
            label.resizeTextMaxSize = 30;
            label.text = value;
            return label;
        }

        private RawImage StickCircle(float diameter, Color color)
        {
            var circle = Graphic<RawImage>(Vector2.zero, diameter, diameter);
            circle.texture = disk;
            circle.color = color;
            return circle;
        }

        private void DrawStick()
        {
            center.rectTransform.anchoredPosition = Vector2.down * 76f;
            center.rectTransform.sizeDelta = new Vector2(154, 42);
            center.resizeTextMaxSize = 24;
            StickCircle(StickDiameter, new Color(0.27f, 0.39f, 0.51f));
            StickCircle(StickDiameter - 6, new Color(0.09f, 0.14f, 0.21f));
            StickCircle(StickTravel * 0.8f, new Color(0.16f, 0.24f, 0.32f));
            StickCircle(7, Color.white);
            center.rectTransform.SetAsLastSibling();
            stickDot = StickCircle(24, new Color(0.26f, 0.95f, 0.9f));
            stickDot.rectTransform.anchoredPosition = StickPosition * StickTravel;
        }

        private void DrawDial(Vector2 pos, float diameter)
        {
            dial = new RadialDial();
            puppetValue.x = Mathf.Clamp01(puppetValue.x);
            if (dialSprite == null)
                dialSprite = Sprite.Create(disk, new Rect(0, 0, disk.width, disk.height),
                    new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);

            const float thickness = 14f;
            dialRadius = (diameter - thickness) * 0.5f;
            dialFill = Graphic<Image>(pos, diameter, diameter);
            dialFill.sprite = dialSprite;
            dialFill.type = Image.Type.Filled;
            dialFill.fillMethod = Image.FillMethod.Radial360;
            dialFill.fillOrigin = (int)Image.Origin360.Top;
            dialFill.fillClockwise = true;
            dialFill.fillAmount = puppetValue.x;
            dialFill.color = new Color(0.02f, 0.68f, 0.56f);
            float innerSize = diameter - 2 * thickness;
            var inner = Graphic<RawImage>(pos, innerSize, innerSize);
            inner.texture = disk;
            inner.color = new Color(0.035f, 0.065f, 0.12f);
            dialPercent = Label(pos, owner.DialText(section, puppetValue.x), innerSize - 8, 44);
            cursor = Graphic<RawImage>(pos + Vector2.up * dialRadius, 16, 16);
            cursor.texture = disk;
            cursor.color = Color.white;
        }

        internal Texture2D CircleTexture()
        {
            if (disk == null)
            {
                disk = new Texture2D(256, 256, TextureFormat.RGBA32, false);
                for (int y = 0; y < 256; y++)
                    for (int x = 0; x < 256; x++)
                        disk.SetPixel(x, y, new Color(1, 1, 1,
                            Mathf.Clamp01(128 - new Vector2(x - 127.5f, y - 127.5f).magnitude)));
                disk.Apply(false, true);
            }
            return disk;
        }

        private void DrawPage()
        {
            ResetTiltConfirmation();
            ClearPanel();
            CircleTexture();
            if (font == null) font = Font.CreateDynamicFontFromOSFont("Meiryo", 30);
            mount = new GameObject("Hand menu mount").transform;
            mount.gameObject.layer = layer;
            RefreshMount();
            var root = new GameObject("Expressions", typeof(RectTransform), typeof(Canvas));
            root.layer = layer;
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            panel = root.transform;
            panel.SetParent(mount, false);
            // Mirror the thumb axis so both menus read upright in a thumbs-up grip.
            bool onHand = hands[side] != null;
            float thumbSign = side == 0 ? 1f : -1f;
            panel.localPosition = new Vector3(onHand ? thumbSign * ThumbClearance : 0f, 0f, TipDistance);
            panel.localRotation = onHand
                ? Quaternion.AngleAxis(-90f * thumbSign, Vector3.forward) * HandTilt
                : ControllerTilt;
            panel.localScale = Vector3.one * (0.00032f * owner.HandMenuScale);
            var background = Graphic<RawImage>(Vector2.zero, 640, 640);
            background.texture = disk;
            background.color = new Color(0.035f, 0.065f, 0.12f, 0.94f);
            center = Label(Vector2.zero, "", 210, 110);
            page = section == Section.Expression ? descriptor.CurrentMenu : null;
            drawnPage = PageFor(page);
            editing = IsSettingsDial(section) || (page != null && descriptor.ActivePuppet != null);
            firstControl = section == Section.Top ? 0 : 1;
            switch (section)
            {
                case Section.Top:
                    labels = TopLabels;
                    break;
                case Section.Setting:
                case Section.MenuSize:
                    labels = new[] { "Menu Size", ConfirmationLabel, owner.LocomotionLabel, "Hand Adjust" };
                    break;
                case Section.HandAdjust:
                case Section.LeftHand:
                case Section.RightHand:
                case Section.LeftX:
                case Section.LeftY:
                case Section.LeftZ:
                case Section.RightX:
                case Section.RightY:
                case Section.RightZ:
                case Section.LeftRotation:
                case Section.RightRotation:
                case Section.LeftRX:
                case Section.LeftRY:
                case Section.LeftRZ:
                case Section.RightRX:
                case Section.RightRY:
                case Section.RightRZ:
                    labels = owner.HandAdjustLabels(section);
                    break;
                case Section.Calibration:
                    labels = CalibrationLabels;
                    break;
                case Section.LoadAvatar:
                    labels = HistoryLabels(history, historyStart);
                    break;
                default:
                    labels = new string[drawnPage.Count];
                    for (int i = 0; i < labels.Length; i++)
                        labels[i] = drawnPage.IsMore(i) ? ExpressionPage.More : drawnPage.Control(page, i)?.name;
                    break;
            }
            int dialSlot = -1;
            if (IsSettingsDial(section))
            {
                armed = false;
                puppetValue = new Vector2(owner.ReadDial(section), 0);
                dialSlot = firstControl + DialSlot(section);
            }
            else if (editing)
            {
                armed = false;
                var puppet = descriptor.ActivePuppet;
                puppetValue = new Vector2(descriptor.GetParameter(puppet.subParameters[0].name), 0);
                if (puppet.AxisCount == 1)
                {
                    int controlIndex = activatedIndex >= 0 && activatedIndex < page.controls.Count &&
                        page.controls[activatedIndex] == puppet ? activatedIndex : page.controls.IndexOf(puppet);
                    if (controlIndex < 0)
                    {
                        Close();
                        return;
                    }
                    dialSlot = firstControl + controlIndex - drawnPage.Start;
                }
                else
                {
                    puppetValue.y = descriptor.GetParameter(puppet.subParameters[1].name);
                    if (puppet.AxisCount == 4)
                        puppetValue = new Vector2(puppetValue.y - descriptor.GetParameter(puppet.subParameters[3].name),
                            puppetValue.x - descriptor.GetParameter(puppet.subParameters[2].name));
                    slots = System.Array.Empty<RawImage>();
                    cursor = Graphic<RawImage>(Vector2.zero, 24, 24);
                    cursor.texture = disk;
                    cursor.color = Color.cyan;
                    return;
                }
            }
            DrawStick();
            slots = new RawImage[labels.Length + firstControl];
            for (int i = 0; i < slots.Length; i++)
            {
                float angle = 2 * Mathf.PI * i / slots.Length;
                var pos = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * 220;
                float diameter = slots.Length > 8 ? 144 : 160;
                slots[i] = Graphic<RawImage>(pos, diameter, diameter);
                slots[i].texture = disk;
                if (i == dialSlot)
                {
                    DrawDial(pos, diameter);
                    continue;
                }
                if (i < firstControl)
                {
                    Label(pos, "Back", 126, 90);
                    continue;
                }
                var control = drawnPage.Control(page, i - firstControl);
                bool icon = control?.icon != null;
                if (icon) Graphic<RawImage>(pos + Vector2.up * 21, 78, 78).texture = control.icon;
                var label = Label(pos - Vector2.up * (icon ? 43 : 0), labels[i - firstControl], 126, icon ? 42 : 90);
                if ((section == Section.Setting || section == Section.MenuSize) && i == firstControl + 1)
                    confirmLabel = label;
                if ((section == Section.Setting || section == Section.MenuSize) && i == firstControl + 2)
                    locomotionLabel = label;
                if (section == Section.HandAdjust && i == firstControl)
                    handAdjustLabel = label;
                if (section == Section.HandAdjust && i == firstControl + 3)
                    handDebugLabel = label;
            }
        }
    }
}
