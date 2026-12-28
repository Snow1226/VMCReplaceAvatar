using UnityEngine;
using VMCReplaceAvatar.Configuration;
using VMCReplaceAvatar.Menus;
using Control = ImitatedExpressionsMenu.Control;
using static VMCReplaceAvatar.Menus.ExpressionNavigation;

namespace VMCReplaceAvatar
{
    public partial class ReplaceAvatar
    {
        private bool _expressionUIEnable;
        private GUIStyle _wheelText;
        private string _wheelHint;
        private float? _menuSaveAt;
        private Control _dragPuppet;
        private float _dragValue;
        private float _dragAngle;
        private Vector2 _dialPress;
        private bool _dialDragged;
        private int _wheelCapture;
        private bool _wheelWasVisible;
        private Section _wheelSection;
        private static readonly Section[] PanelSections = { Section.Expression, Section.Setting };
        private static readonly string[] PanelLabels = System.Array.ConvertAll(PanelSections, section => section.ToString());

        private const float MinMenuScale = 0.5f, MaxMenuScale = 2f;
        internal float HandMenuScale => Mathf.Clamp(_config.HandMenuScale, MinMenuScale, MaxMenuScale);
        internal float MenuSizeDial
        {
            get => Mathf.InverseLerp(MinMenuScale, MaxMenuScale, HandMenuScale);
            set
            {
                _config.HandMenuScale = Mathf.Lerp(MinMenuScale, MaxMenuScale, value);
                ScheduleMenuSave();
            }
        }

        // Coalesce slider and dial changes even if the menu stays open.
        private void ScheduleMenuSave() => _menuSaveAt = Time.unscaledTime + 0.25f;

        internal void FlushMenuSettings()
        {
            if (!_menuSaveAt.HasValue) return;
            ConfigStore.Save(_config);
            _menuSaveAt = null;
        }

        internal void ToggleHandConfirmation()
        {
            _config.HandMenuConfirmOnTilt = !HandMenuConfirmOnTilt;
            _handMenu.ResetTiltConfirmation();
            ScheduleMenuSave();
            FlushMenuSettings();
        }
        internal float HandMenuHoldSeconds => Mathf.Clamp(_config.HandMenuHoldSeconds, 0.2f, 2f);
        internal bool HandMenuUseXA => _config.HandMenuUseXA;
        internal bool HandMenuConfirmOnTilt => _config.HandMenuConfirmOnTilt;

        private void UpdateWheelVisibility()
        {
            bool visible = _displayUI && _expressionUIEnable && _setup == null && _handMenu != null;
            if (!visible && _wheelWasVisible)
            {
                FlushMenuSettings();
                ReleaseWheel();
                if (_wheelSection == Section.Expression && _handMenu != null && !_handMenu.ShowingExpressions && _handMenu.Expressions != null)
                    _handMenu.CloseExpressions();
                _wheelSection = Section.Top;
            }
            _wheelWasVisible = visible;
        }

        private void ReleaseWheel()
        {
            if (_wheelCapture != 0 && GUIUtility.hotControl == _wheelCapture)
                GUIUtility.hotControl = 0;
            _wheelCapture = 0;
            _dragPuppet = null;
        }

        private void DrawExpressionPanel(float width)
        {
            GUILayout.Label("Expression", _heading);
            var descriptor = _wheelSection == Section.Expression ? _handMenu.Expressions : null;
            float size = Mathf.Max(80, width - 34);
            var rect = GUILayoutUtility.GetRect(size, size, GUILayout.ExpandWidth(false));
            DrawExpressionWheel(descriptor, rect);
            if (Event.current.type == EventType.Layout) _wheelHint = WheelHint(descriptor);
            if (_wheelHint != null) GUILayout.Label(_wheelHint, _value);
            bool gestures = GUILayout.Toggle(_config.ControllerGestures, "Controller gestures");
            if (gestures != _config.ControllerGestures)
            {
                _config.ControllerGestures = gestures;
                if (!gestures) _gestures.Release();
                ConfigStore.Save(_config);
            }

            GUILayout.Space(8);
            GUILayout.Label("Menu settings", _heading);
            bool useXA = HandMenuUseXA;
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Label("Menu button");
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Y/B", useXA ? GUI.skin.button : _primary, GUILayout.Width(58))) useXA = false;
                if (GUILayout.Button("X/A", useXA ? _primary : GUI.skin.button, GUILayout.Width(58))) useXA = true;
            }
            bool onTilt = HandMenuConfirmOnTilt;
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Label("Confirm");
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Trigger", onTilt ? GUI.skin.button : _primary, GUILayout.Width(76))) onTilt = false;
                if (GUILayout.Button("Full tilt", onTilt ? _primary : GUI.skin.button, GUILayout.Width(76))) onTilt = true;
            }
            float scale = MenuSlider("Menu Size", HandMenuScale, MinMenuScale, MaxMenuScale, "P0");
            float hold = MenuSlider("Hold time", HandMenuHoldSeconds, 0.2f, 2f, "0.00 's'");
            if (GUILayout.Button("Restore menu defaults"))
            {
                useXA = false;
                onTilt = true;
                scale = 1f;
                hold = 0.5f;
            }
            if (useXA != HandMenuUseXA || onTilt != HandMenuConfirmOnTilt ||
                scale != HandMenuScale || hold != HandMenuHoldSeconds)
            {
                if (useXA != HandMenuUseXA) _handMenu.CancelMenuPresses();
                if (onTilt != HandMenuConfirmOnTilt) _handMenu.ResetTiltConfirmation();
                _config.HandMenuUseXA = useXA;
                _config.HandMenuConfirmOnTilt = onTilt;
                _config.HandMenuScale = scale;
                _config.HandMenuHoldSeconds = hold;
                ScheduleMenuSave();
                if (GUIUtility.hotControl == 0) FlushMenuSettings();
            }
            if (Event.current.rawType == EventType.MouseUp) FlushMenuSettings();
        }

        private float MenuSlider(string label, float value, float min, float max, string format)
        {
            using (new GUILayout.HorizontalScope())
            {
                GUILayout.Label(label);
                GUILayout.FlexibleSpace();
                GUILayout.Label(value.ToString(format), _value);
            }
            float next = GUILayout.HorizontalSlider(value, min, max);
            return next == value ? value : Mathf.Round(next * 100f) / 100f;
        }

        private static Rect Centered(Vector2 point, float width, float height) =>
            new Rect(point.x - width / 2, point.y - height / 2, width, height);

        private void Circle(Vector2 point, float diameter, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(Centered(point, diameter, diameter), _handMenu.CircleTexture());
            GUI.color = old;
        }

        private static Vector2 WheelDirection(float turns)
        {
            float angle = turns * 2 * Mathf.PI;
            return new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));
        }

        private string WheelHint(ImitatedDescriptor descriptor)
        {
            if (_wheelSection == Section.Expression && descriptor == null) return "No Expression menu on this avatar.";
            if (IsSettingsDial(_wheelSection) || descriptor?.ActivePuppet?.AxisCount == 1)
                return "Drag to adjust. Left-click the dial to finish.";
            if (descriptor == null || descriptor.ActivePuppet == null) return null;
            return "Drag the center pad. Back to finish.";
        }

        private string[] WheelLabels()
        {
            switch (_wheelSection)
            {
                case Section.Top: return PanelLabels;
                case Section.Setting:
                case Section.MenuSize: return new[] { "Menu Size", _handMenu.ConfirmationLabel, LocomotionLabel, "Hand Adjust" };
                default: return _wheelSection == Section.HandAdjust || IsHandPage(_wheelSection) || IsOffset(_wheelSection)
                    ? HandAdjustLabels(_wheelSection) : System.Array.Empty<string>();
            }
        }

        private void SelectWheelItem(int index, ImitatedDescriptor descriptor)
        {
            if (index < 0)
            {
                if (IsOffset(_wheelSection) || IsHandPage(_wheelSection)) _wheelSection = HandParent(_wheelSection);
                else if (_wheelSection == Section.MenuSize || _wheelSection == Section.HandAdjust) _wheelSection = Section.Setting;
                else if (descriptor != null && _handMenu.BackExpression()) _handMenu.RefreshExpressionPage();
                else _wheelSection = Section.Top;
                return;
            }
            switch (_wheelSection)
            {
                case Section.Top:
                    _wheelSection = PanelSections[index];
                    break;
                case Section.Expression:
                    if (_handMenu.ActivateExpression(index)) _handMenu.RefreshExpressionPage();
                    break;
                case Section.Setting:
                    if (index == 0) _wheelSection = Section.MenuSize;
                    else if (index == 1) ToggleHandConfirmation();
                    else if (index == 2) ToggleLocomotion();
                    else _wheelSection = Section.HandAdjust;
                    break;
                case Section.HandAdjust:
                    _wheelSection = SelectHandAdjust(index);
                    break;
                case Section.LeftHand:
                case Section.RightHand:
                case Section.LeftRotation:
                case Section.RightRotation:
                    _wheelSection = HandAxes(_wheelSection)[index];
                    break;
            }
        }

        private void DrawExpressionWheel(ImitatedDescriptor descriptor, Rect rect)
        {
            if (_wheelText == null)
                _wheelText = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter, wordWrap = true, fontSize = 11,
                    clipping = TextClipping.Clip, padding = new RectOffset()
                };
            var menu = descriptor?.CurrentMenu;
            var puppet = descriptor?.ActivePuppet;
            bool sizing = IsSettingsDial(_wheelSection);
            var labels = WheelLabels();
            var ev = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive, rect);
            float size = rect.width;
            var center = rect.center;
            Circle(center, size, new Color(0.035f, 0.065f, 0.12f));
            int first = _wheelSection == Section.Top ? 0 : 1;
            var view = _handMenu.PageFor(menu);
            int count = (menu == null ? labels.Length : view.Count) + first;
            float diameter = size * (count > 8 ? 0.225f : 0.25f);
            int hit = -1;
            Vector2 pad = center;
            float radius = diameter * 0.43f;
            bool multiAxis = puppet != null && puppet.AxisCount > 1;
            for (int i = 0; i < count; i++)
            {
                var pos = center + WheelDirection((float)i / count) * (size * 0.344f);
                var control = view.Control(menu, i - first);
                bool hover = (ev.mousePosition - pos).sqrMagnitude <= diameter * diameter / 4;
                bool selected = sizing ? i == first + DialSlot(_wheelSection) : puppet != null && control == puppet;
                string title = i < first ? "Back" : menu == null ? labels[i - first] :
                    view.IsMore(i - first) ? ExpressionPage.More : control?.name;
                if (hover && (i < first || (puppet == null && !sizing) || selected))
                    hit = i;
                bool adjusted = _wheelSection == Section.HandAdjust && HandOptionActive(i - first);
                Circle(pos, diameter, adjusted && !hover ? new Color(0.02f, 0.55f, 0.4f) :
                    _handMenu.SlotColor(control, (hover && hit == i) || selected));
                if (selected && !multiAxis)
                {
                    pad = pos;
                    float value = sizing ? ReadDial(_wheelSection) : Mathf.Clamp01(descriptor.GetParameter(puppet.subParameters[0]?.name));
                    Circle(pos, diameter - 8, new Color(0.06f, 0.11f, 0.17f));
                    if (ev.type == EventType.Repaint)
                        for (int tick = 0; tick < 60 * value; tick++)
                            Circle(pos + WheelDirection(tick / 60f) * radius, 5, new Color(0.02f, 0.68f, 0.56f));
                    Circle(pos + WheelDirection(value) * radius, 7, Color.white);
                    GUI.Label(Centered(pos, diameter - 8, 22), DialText(_wheelSection, value), _wheelText);
                    continue;
                }
                bool icon = control?.icon != null;
                if (icon) GUI.DrawTexture(Centered(pos - Vector2.up * 8, diameter * 0.48f, diameter * 0.48f),
                    control.icon, ScaleMode.ScaleToFit);
                GUI.Label(Centered(pos + Vector2.up * (icon ? diameter * 0.25f : 0),
                    diameter * 0.88f, icon ? 16 : diameter * 0.68f), title ?? "", _wheelText);
            }
            if (multiAxis)
            {
                radius = size * 0.18f;
                Circle(center, radius * 2, new Color(0.15f, 0.2f, 0.29f));
                var p = puppet.subParameters;
                float Read(int i) => descriptor.GetParameter(p[i]?.name);
                var axis = puppet.AxisCount == 4 ? new Vector2(Read(1) - Read(3), Read(2) - Read(0))
                    : new Vector2(Read(0), -Read(1));
                Circle(center + Vector2.ClampMagnitude(axis, 1f) * radius, 9, Color.cyan);
            }
            else
            {
                // IMGUI's vertical axis points down, unlike the controller and world canvas.
                var stick = _handMenu.StickPosition;
                float unit = size / 640f;
                float travel = HandExpressionMenu.StickTravel * unit;
                Circle(center, HandExpressionMenu.StickDiameter * unit, new Color(0.27f, 0.39f, 0.51f));
                Circle(center, (HandExpressionMenu.StickDiameter - 6) * unit, new Color(0.09f, 0.14f, 0.21f));
                Circle(center, travel * 0.8f, new Color(0.16f, 0.24f, 0.32f));
                Circle(center, 7 * unit, Color.white);
                Circle(center + new Vector2(stick.x, -stick.y) * travel,
                    24 * unit, new Color(0.26f, 0.95f, 0.9f));
            }

            if (ev.GetTypeForControl(id) == EventType.MouseDown && ev.button == 0 && rect.Contains(ev.mousePosition))
            {
                if (hit >= 0 && (hit < first || (puppet == null && !sizing)))
                    SelectWheelItem(hit - first, descriptor);
                else if ((sizing || puppet != null) && Vector2.Distance(pad, ev.mousePosition) <= radius + 6)
                {
                    GUIUtility.hotControl = id;
                    _wheelCapture = id;
                    _dragPuppet = puppet;
                    _dialPress = ev.mousePosition;
                    _dialDragged = false;
                    _dragValue = sizing ? ReadDial(_wheelSection) : descriptor.GetParameter(puppet.subParameters[0]?.name);
                    _dragAngle = DialAngle(ev.mousePosition - pad);
                }
                ev.Use();
            }
            if (GUIUtility.hotControl != id) return;
            if ((!sizing && puppet == null) || puppet != _dragPuppet)
            {
                ReleaseWheel();
                return;
            }
            if ((ev.mousePosition - _dialPress).sqrMagnitude > 16f &&
                (ev.type == EventType.MouseDrag || ev.type == EventType.MouseUp)) _dialDragged = true;
            if (ev.type == EventType.MouseUp && ev.button == 0)
            {
                ReleaseWheel();
                if (!multiAxis && !_dialDragged && Vector2.Distance(pad, ev.mousePosition) <= radius + 6)
                    SelectWheelItem(-1, descriptor);
                ev.Use();
            }
            else if (ev.type == EventType.MouseDrag)
            {
                var delta = ev.mousePosition - pad;
                if (multiAxis) _handMenu.SetPanelPuppet(Vector2.ClampMagnitude(new Vector2(delta.x, -delta.y) / radius, 1));
                else if (_dialDragged && delta.sqrMagnitude > 16)
                {
                    float angle = DialAngle(delta);
                    _dragValue = Mathf.Clamp01(_dragValue + Mathf.DeltaAngle(_dragAngle, angle) / 360);
                    _dragAngle = angle;
                    if (sizing) WriteDial(_wheelSection, _dragValue);
                    else _handMenu.SetPanelPuppet(new Vector2(RadialDial.Snap(_dragValue), 0));
                }
                ev.Use();
            }
        }

        private static float DialAngle(Vector2 delta) => Mathf.Atan2(delta.x, -delta.y) * Mathf.Rad2Deg;
    }
}
