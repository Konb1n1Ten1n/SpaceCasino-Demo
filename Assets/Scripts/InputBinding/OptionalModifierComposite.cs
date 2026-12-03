using System.ComponentModel;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.Utilities;

/// <summary>
/// Modifier パートが未バインドの場合は修飾キー要求を無視するボタン用コンポジット。
/// 単一キーと修飾キー付きキーを同じアクション定義で扱うために使用する。
/// </summary>
[DisplayStringFormat("{modifier}+{binding}")]
[DisplayName("Optional Modifier")]
public class OptionalModifierComposite : InputBindingComposite<float>
{
    [InputControl(layout = "Button")] public int modifier;
    [InputControl(layout = "Button")] public int binding;

    public override float EvaluateMagnitude(ref InputBindingCompositeContext context)
    {
        return ModifierIsSatisfied(ref context) ? context.EvaluateMagnitude(binding) : default;
    }

    public override float ReadValue(ref InputBindingCompositeContext context)
    {
        return ModifierIsSatisfied(ref context) ? context.ReadValue<float>(binding) : default;
    }

    bool ModifierIsSatisfied(ref InputBindingCompositeContext context)
    {
        // Modifier パートに何も解決されていない場合は、単一キーとして扱う。
        if (!IsPartBound(ref context, modifier))
            return true;

        return context.ReadValueAsButton(modifier);
    }

    static bool IsPartBound(ref InputBindingCompositeContext context, int part)
    {
        foreach (var control in context.controls)
        {
            if (control.part == part)
                return true;
        }

        return false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Register()
    {
        InputSystem.RegisterBindingComposite<OptionalModifierComposite>("OptionalModifier");
    }
}
