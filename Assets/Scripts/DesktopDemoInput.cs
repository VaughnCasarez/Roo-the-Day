using UnityEngine;
using UnityEngine.InputSystem;

public static class DesktopDemoInput
{
    public static Vector2 ReadMovement(ref Vector2 keyboardMovement)
    {
        var keyboard = Keyboard.current;
        Vector2 target = Vector2.zero;
        if (keyboard != null)
        {
            target.x = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f)
                     - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f);
            target.y = (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f)
                     - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f);
        }

        keyboardMovement.x = UpdateAxis(keyboardMovement.x, target.x);
        keyboardMovement.y = UpdateAxis(keyboardMovement.y, target.y);

        var gamepad = Gamepad.current;
        Vector2 stick = gamepad != null ? gamepad.leftStick.ReadValue() : Vector2.zero;
        return new Vector2(
            Mathf.Abs(stick.x) > Mathf.Abs(keyboardMovement.x) ? stick.x : keyboardMovement.x,
            Mathf.Abs(stick.y) > Mathf.Abs(keyboardMovement.y) ? stick.y : keyboardMovement.y);
    }

    public static Vector2 ReadMouseDelta()
    {
        var mouse = Mouse.current;
        return mouse != null ? mouse.delta.ReadValue() * 0.1f : Vector2.zero;
    }

    private static float UpdateAxis(float current, float target)
    {
        if (target != 0f && current * target < 0f) current = 0f;
        return Mathf.MoveTowards(current, target, 3f * Time.deltaTime);
    }
}
