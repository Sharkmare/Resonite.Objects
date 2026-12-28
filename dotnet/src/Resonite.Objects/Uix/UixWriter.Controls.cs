using Resonite.Code.Syntax;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Resonite.Objects.Uix.UixValues;

namespace Resonite.Objects.Uix;

public static partial class UixWriter
{
    private sealed partial class Build
    {
        // buildUIX's tabs without the ButtonValueSet<int> on each tab, a press action Resonite.Code writes.
        private void TabsElement(UiBuilder ui, UixElement element, (float MinWidth, float MinHeight, float PreferredWidth, float PreferredHeight, float FlexibleWidth, float FlexibleHeight) sizesBefore)
        {
            var labels = ((JsonArray)element.Prop("labels")!).Select((label, index) => label is not null && label.GetValueKind() == JsonValueKind.String
                ? label.GetValue<string>() : label?.ToJsonString() ?? "null").ToList();
            int selected = (int)DoubleProp(element, "selected");
            float tabHeight = NumberProp(element, "tabHeight");
            float tabSpacing = NumberProp(element, "tabSpacing");
            var tabColor = ColorProp(element, "tabColor");
            var selectedColor = ColorProp(element, "selectedColor");
            UiColor? tabTextColor = element.Prop("tabTextColor") is { } textNode ? Color(textNode, element.Context("tabTextColor")) : null;

            var outerRoot = ui.Root;
            var outer = ui.VerticalLayout(0f, UiPadding.None, null);
            var selectedField = outer.Slot.Attach("ValueField<int>").Set("Value", selected.ToString(CultureInfo.InvariantCulture));

            ui.PushStyle();
            ui.Style.MinHeight = tabHeight;
            ui.Style.PreferredHeight = tabHeight;
            ui.Style.FlexibleHeight = 0f;
            ui.HorizontalLayout(tabSpacing, UiPadding.None, null);
            for (int index = 0; index < labels.Count; index++)
            {
                int textsBefore = ui.Texts.Count;
                var button = ui.Button(labels[index], null, tabColor, UiColor.White);
                foreach (var text in ui.Texts.Skip(textsBefore).ToList())
                    FinishText(text);
                SelectedLook(ui, button, "int", selectedField.Field("Value"), index.ToString(CultureInfo.InvariantCulture), selectedColor, tabColor);
                if (tabTextColor is { } color && UiBuilder.FirstText(button.Slot) is { } label)
                    ui.WriteColor(label, "Color", color);
            }
            ui.NestOut();
            ui.PopStyle();

            ui.PushStyle();
            ui.Style.FlexibleHeight = 1f;
            ui.Style.MinHeight = 0f;
            ui.Style.PreferredHeight = -1f;
            var host = ui.OverlappingLayout(UiPadding.None, null);
            ui.PopStyle();

            Finish(element, outer.Slot);
            Register(element, outer.Slot, outer);
            ui.Style.Sizes = sizesBefore;
            foreach (var page in element.Children)
                Element(ui, page);
            UnwindTo(ui, outerRoot);
            for (int index = 0; index < host.Slot.Children.Count; index++)
                host.Slot.Children[index].Attach("ValueEqualityDriver<int>").Set("TargetValue", selectedField.Field("Value"))
                    .Set("Reference", index.ToString(CultureInfo.InvariantCulture)).Set("Target", host.Slot.Children[index].Field("Active"));
        }

        // NormalColor follows whether the button's value is the field's, so the chosen option shows.
        private static void SelectedLook(UiBuilder ui, UiComponent button, string valueType, UiReference field, string value, UiColor selectedColor, UiColor color)
        {
            var equality = button.Slot.Attach($"ValueEqualityDriver<{valueType}>").Set("TargetValue", field).Set("Reference", value);
            var look = button.Slot.Attach("BooleanValueDriver<colorX>").Set("TrueValue", selectedColor.Text).Set("FalseValue", color.Text);
            equality.Set("Target", look.Field("State"));
            if (ui.ColorDrivers(button).Count == 0)
                throw new UixSpecException(["a tab or option button has no colour driver; Button.OnAttach makes one when the button has an image"]);
            look.Set("TargetField", button.Field("ColorDrivers[0].NormalColor"));
            button.Set("BaseColor", UiColor.White.Text);
        }

        // buildUIX's dropdown less its ButtonToggle and ButtonValueSets, the presses Resonite.Code writes.
        private (UiSlot Slot, UiComponent Main) DropdownElement(UiBuilder ui, UixElement element)
        {
            string valueType = StringProp(element, "valueType");
            float height = NumberProp(element, "height");
            float optionHeight = NumberProp(element, "optionHeight");
            float optionSpacing = NumberProp(element, "optionSpacing");
            float listGap = NumberProp(element, "listGap");
            var headerColor = ColorProp(element, "color");
            var optionColor = ColorProp(element, "optionColor");
            var selectedColor = ColorProp(element, "selectedColor");
            bool open = BoolProp(element, "open");

            var labels = new List<string>();
            var values = new List<string>();
            var options = (JsonArray)element.Prop("options")!;
            for (int index = 0; index < options.Count; index++)
            {
                string context = $"{element.Context("options")}[{index}]";
                if (options[index] is JsonObject option)
                {
                    labels.Add(String(option["label"], context + ".label"));
                    values.Add(Literal(valueType, option["value"] ?? option["label"]!, context + (option.ContainsKey("value") ? ".value" : ".label")));
                }
                else
                {
                    var node = options[index] ?? throw new UixSpecException([$"{context} is null"]);
                    labels.Add(node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : node.ToJsonString());
                    values.Add(Literal(valueType, node, context));
                }
            }

            var column = ui.VerticalLayout(listGap, UiPadding.None, null);
            UiReference field;
            UiComponent main;
            string? current = element.Prop("value") is { } valueNode ? Literal(valueType, valueNode, element.Context("value")) : null;
            if (element.Bind is not null)
            {
                if (current is null && element.Bind["dynvar"] is null)
                    throw new UixSpecException([$"element '{element.Label}': a dropdown bound to another element needs props.value, the option it shows; the writer does not read the bound field"]);
                field = BindField(element, column.Slot, valueType, null);
                main = column;
            }
            else
            {
                main = column.Slot.Attach($"ValueField<{valueType}>");
                field = main.Field("Value");
            }
            if (current is not null)
                SetField(field, current);
            current ??= DefaultLiteral(valueType);
            int shown = values.IndexOf(current!);
            string headerLabel = labels[shown >= 0 ? shown : 0];

            ui.PushStyle();
            ui.Style.MinHeight = height;
            ui.Style.PreferredHeight = height;
            ui.Style.FlexibleHeight = 0f;
            ui.Button(headerLabel, null, headerColor, UiColor.White);
            ui.PopStyle();

            ui.PushStyle();
            float listHeight = optionHeight * labels.Count + optionSpacing * Math.Max(0, labels.Count - 1);
            ui.Style.MinHeight = listHeight;
            ui.Style.PreferredHeight = listHeight;
            ui.Style.FlexibleHeight = 0f;
            var list = ui.VerticalLayout(optionSpacing, UiPadding.None, null);
            ui.PopStyle();
            list.Slot.Members["Active"] = UiBuilder.Bool(open);

            ui.PushStyle();
            ui.Style.MinHeight = optionHeight;
            ui.Style.PreferredHeight = optionHeight;
            ui.Style.FlexibleHeight = 0f;
            for (int index = 0; index < labels.Count; index++)
            {
                var button = ui.Button(labels[index], null, optionColor, UiColor.White);
                SelectedLook(ui, button, valueType, field, values[index], selectedColor, optionColor);
            }
            ui.PopStyle();
            ui.NestOut();
            return (column.Slot, main);
        }

        // As buildUIX, an icon's slot is made first for ForceNext and its tint written after, by the hook.
        private UiComponent ButtonElement(UiBuilder ui, UixElement element)
        {
            string label = StringProp(element, "label");
            UiColor? tint = element.Prop("tint") is { } tintNode ? Color(tintNode, element.Context("tint")) : null;
            UiComponent button;
            if (element.Prop("icon") is { } iconNode)
            {
                var iconTint = ColorProp(element, "iconTint");
                float split = NumberProp(element, "textSplit");
                var slot = ui.Empty("Button");
                var sprite = Sprite(iconNode, slot, element, "icon");
                ui.ForceNext = slot;
                button = label.Length == 0 ? ui.Button(null, sprite, tint, iconTint) : ui.Button(label, sprite, null, iconTint, split);
                if (tint is { } given)
                    ui.WriteColor(slot.Get("Image")!, "Tint", given);
            }
            else
            {
                if (element.Has("iconTint") || element.Has("textSplit"))
                    throw new UixSpecException([$"element '{element.Label}': props.iconTint and props.textSplit shape an icon, and there is no props.icon"]);
                button = ui.Button(label, null, tint, UiColor.White);
            }
            if (element.Prop("labelColor") is { } labelColor && UiBuilder.FirstText(button.Slot) is { } text)
                ui.WriteColor(text, "Color", Color(labelColor, element.Context("labelColor")));
            if (element.Prop("colors") is { } colors)
                ButtonColors(ui, button, colors, element);
            return button;
        }

        // The tint renders as BaseColor times the driver's colour, so BaseColor stays white.
        private static void ButtonColors(UiBuilder ui, UiComponent button, JsonNode colors, UixElement element)
        {
            string context = element.Context("colors");
            if (colors is not JsonObject given)
                throw new UixSpecException([$"{context} is an object with any of {string.Join(", ", ButtonColorKeys)}"]);
            var driver = ui.ColorDrivers(button)[0];
            button.Set("BaseColor", UiColor.White.Text);
            foreach (var (key, value) in given)
            {
                var color = Color(value, $"{context}.{key}");
                switch (key.ToLowerInvariant())
                {
                    case "normal": driver.Set("NormalColor", color); break;
                    case "highlight": driver.Set("HighlightColor", color); break;
                    case "press": driver.Set("PressColor", color); break;
                    case "disabled": driver.Set("DisabledColor", color); break;
                    default: throw new UixSpecException([$"{context}.{key} is not a button colour; valid: {string.Join(", ", ButtonColorKeys)}"]);
                }
            }
        }

        private UiComponent SliderElement(UiBuilder ui, UixElement element)
        {
            string valueType = StringProp(element, "valueType");
            float height = NumberProp(element, "height");
            double min = DoubleProp(element, "min");
            double max = DoubleProp(element, "max");
            double value = element.Prop("value") is { } valueNode ? Double(valueNode, element.Context("value")) : min;
            string Typed(double number, string key) => TypedNumber(valueType, number, element.Context(key));
            bool integers = BoolProp(element, "integers");
            var slider = ui.Slider(valueType, height, Typed(value, "value"), Typed(min, "min"), Typed(max, "max"), integers);
            if (element.Bind is not null)
            {
                var field = BindField(element, slider.Slot, valueType, Typed(value, "value"));
                ValueCopy(slider.Slot, valueType, slider.Field("Value"), field, writeBack: true);
            }
            return slider;
        }

        private UiComponent CheckboxElement(UiBuilder ui, UixElement element)
        {
            bool state = BoolProp(element, "state");
            UiComponent checkbox;
            if (element.Prop("label") is { } labelNode)
            {
                bool labelFirst = BoolProp(element, "labelFirst");
                checkbox = ui.Checkbox(String(labelNode, element.Context("label")), state, labelFirst);
            }
            else
            {
                if (element.Has("labelFirst"))
                    throw new UixSpecException([$"{element.Context("labelFirst")} places a label, and there is no props.label"]);
                checkbox = ui.Checkbox(state);
            }
            if (element.Bind is not null)
                checkbox.Set("TargetState", BindField(element, checkbox.Slot, "bool", UiBuilder.Bool(state)));
            return checkbox;
        }

        private UiComponent TextFieldElement(UiBuilder ui, UixElement element)
        {
            string text = StringProp(element, "text");
            string? prompt = element.Prop("prompt") is { } promptNode ? String(promptNode, element.Context("prompt")) : null;
            bool richText = BoolProp(element, "richText");
            var textField = ui.TextField(text, richText, prompt);
            var label = UiBuilder.FirstText(textField.Slot)!;
            if (BoolProp(element, "password"))
                label.Set("MaskPattern", RcodeText.String("*"));
            if (element.Bind is not null)
            {
                var field = BindField(element, textField.Slot, "string", RcodeText.String(text));
                ValueCopy(textField.Slot, "string", label.Field("Content"), field, writeBack: true);
            }
            return textField;
        }

        // The ProgressBar drives its fill image's anchors, and a bind drives the bar one way.
        private (UiSlot Slot, UiComponent Main) ProgressBarElement(UiBuilder ui, UixElement element)
        {
            float height = NumberProp(element, "height");
            float value = NumberProp(element, "value");
            if (value is < 0f or > 1f)
                throw new UixSpecException([string.Create(CultureInfo.InvariantCulture, $"{element.Context("value")} {value} is outside 0 to 1")]);
            var color = ColorProp(element, "color");
            var fillColor = ColorProp(element, "fillColor");
            ui.PushStyle();
            ui.Style.MinHeight = height;
            ui.Style.PreferredHeight = height;
            ui.Style.FlexibleHeight = 0f;
            var background = ui.Panel(color);
            ui.PopStyle();
            var fill = ui.Image(fillColor).Set("InteractionTarget", "false");
            ui.SetRect(fill.Slot, "AnchorMin", UiFloat2.Zero);
            ui.SetRect(fill.Slot, "AnchorMax", new UiFloat2(value, 1f));
            ui.SetRect(fill.Slot, "OffsetMin", UiFloat2.Zero);
            ui.SetRect(fill.Slot, "OffsetMax", UiFloat2.Zero);
            var fillRect = fill.Slot.Get("RectTransform")!;
            var bar = UiBuilder.AttachUi(background.Slot, "ProgressBar").Set("AnchorMin", fillRect.Field("AnchorMin")).Set("AnchorMax", fillRect.Field("AnchorMax"));
            if (element.Prop("power") is { } powerNode)
                bar.Set("Power", Float(Number(powerNode, element.Context("power"))));
            bar.Set("Progress", Float(value));
            ui.NestOut();
            if (element.Bind is not null)
                ValueCopy(background.Slot, "float", BindField(element, background.Slot, "float", Float(value)), bar.Field("Progress"), writeBack: false);
            return (background.Slot, bar);
        }

        // The slot comes first so a dynvar bind has a home before the ValueRadio exists.
        private (UiSlot Slot, UiComponent Main) RadioElement(UiBuilder ui, UixElement element)
        {
            string valueType = String(element.Prop("valueType"), element.Context("valueType"));
            string? label = element.Prop("label") is { } labelNode ? String(labelNode, element.Context("label")) : null;
            var slot = ui.Empty("Radio");
            var field = BindField(element, slot, valueType, null);
            string option = Literal(valueType, element.Prop("value")!, element.Context("value"));
            float size = Math.Max(ui.Style.MinHeight, ui.Style.PreferredHeight);
            if (size <= 0f)
                size = DefaultControlHeight;
            if (label is not null)
                ui.NestInto(slot);
            else
                ui.ForceNext = slot;
            var radio = ui.ValueRadio(valueType, field, option);
            if (label is not null)
            {
                var strip = radio.Slot.Parent == slot ? radio.Slot : radio.Slot.Parent!;
                ui.SetRect(strip, "AnchorMin", UiFloat2.Zero);
                ui.SetRect(strip, "AnchorMax", new UiFloat2(0f, 1f));
                ui.SetRect(strip, "OffsetMin", UiFloat2.Zero);
                ui.SetRect(strip, "OffsetMax", new UiFloat2(size, 0f));
                var text = ui.Text(label, bestFit: true, UiAlignment.MiddleLeft);
                ui.SetRect(text.Slot, "AnchorMin", UiFloat2.Zero);
                ui.SetRect(text.Slot, "AnchorMax", UiFloat2.One);
                ui.SetRect(text.Slot, "OffsetMin", new UiFloat2(size + RadioLabelGap, 0f));
                ui.SetRect(text.Slot, "OffsetMax", UiFloat2.Zero);
                ui.NestOut();
            }
            return (slot, radio);
        }

        // ValueCopy<T> drives Target from Source, and WriteBack sends a write to Target back to Source.
        private static void ValueCopy(UiSlot slot, string valueType, UiReference source, UiReference target, bool writeBack) =>
            slot.Attach($"ValueCopy<{valueType}>").Set("Source", source).Set("Target", target).Set("WriteBack", UiBuilder.Bool(writeBack));

        // Only elements built earlier can be bound, since the writer resolves an id as it goes.
        private UiReference BindField(UixElement element, UiSlot slot, string valueType, string? initial)
        {
            var bind = element.Bind!;
            string context = $"element '{element.Label}' bind";
            if (bind["dynvar"] is { } dynvarNode)
            {
                var variable = slot.Attach($"DynamicValueVariable<{valueType}>").Set("VariableName", RcodeText.String(String(dynvarNode, context + ".dynvar")));
                if (initial is not null)
                    variable.Set("Value", initial);
                return variable.Field("Value");
            }
            string target = String(bind["targetId"], context + ".targetId")[1..];
            bool wantSlot = false;
            if (target.IndexOf(':') is var colon and >= 0)
            {
                if (target[(colon + 1)..] != "slot")
                    throw new UixSpecException([$"{context}.targetId '#{target}': only the ':slot' suffix is supported"]);
                target = target[..colon];
                wantSlot = true;
            }
            if (!_built.TryGetValue(target, out var built))
                throw new UixSpecException([$"{context}.targetId '#{target}': no element with id '{target}' is built yet; ids are declared earlier in the spec (built so far: {(_built.Count == 0 ? "none" : string.Join(", ", _built.Keys))})"]);
            string? member = bind["member"] is { } memberNode ? String(memberNode, context + ".member") : null;
            if (member is null)
                throw new UixSpecException([$"{context}.targetId '#{target}' names a {(wantSlot ? "slot" : built.Main.Type)}, not a field; add 'member'"]);
            if (wantSlot)
                return built.Slot.Field(member is "ActiveSelf" or "ActiveSelf_Field" ? "Active" : member);
            return built.Main.Field(member);
        }
    }
}
