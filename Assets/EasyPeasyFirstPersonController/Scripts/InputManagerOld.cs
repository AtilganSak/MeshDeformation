using UnityEngine;
using UnityEngine.InputSystem;

namespace EasyPeasyFirstPersonController
{
    public class InputManagerOld : MonoBehaviour, IInputManager
    {
        public Vector2 moveInput { get; private set; }
        public Vector2 lookInput { get; private set; }
        public bool jump { get; private set; }
        public bool sprint { get; private set; }
        public bool crouch { get; private set; }
        public bool slide { get; private set; }

        public float lookSensitivity = 0.1f;

        private void Update()
        {
            moveInput = Vector2.zero;
            lookInput = Vector2.zero;
            jump = false;
            sprint = false;
            crouch = false;
            slide = false;

            if (Keyboard.current != null)
            {
                float x = (Keyboard.current.dKey.isPressed ? 1f : 0f) - (Keyboard.current.aKey.isPressed ? 1f : 0f);
                float y = (Keyboard.current.wKey.isPressed ? 1f : 0f) - (Keyboard.current.sKey.isPressed ? 1f : 0f);
                moveInput = new Vector2(x, y);

                jump = Keyboard.current.spaceKey.isPressed;
                sprint = Keyboard.current.leftShiftKey.isPressed;
                crouch = Keyboard.current.leftCtrlKey.isPressed;
                slide = Keyboard.current.leftCtrlKey.isPressed;
            }

            if (Mouse.current != null)
            {
                lookInput = Mouse.current.delta.ReadValue() * lookSensitivity;
            }

            if (Gamepad.current != null)
            {
                if (moveInput == Vector2.zero)
                {
                    moveInput = Gamepad.current.leftStick.ReadValue();
                }

                if (lookInput == Vector2.zero)
                {
                    lookInput = Gamepad.current.rightStick.ReadValue() * lookSensitivity;
                }

                if (!jump) jump = Gamepad.current.buttonSouth.isPressed;
                if (!sprint) sprint = Gamepad.current.leftStickButton.isPressed;
                if (!crouch) crouch = Gamepad.current.buttonEast.isPressed;
                if (!slide) slide = Gamepad.current.buttonEast.isPressed;
            }
        }
    }
}