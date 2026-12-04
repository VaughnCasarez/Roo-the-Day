using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class AN_HeroController : MonoBehaviour
{
    [Tooltip("Character settings (rigid body)")]
    public float MoveSpeed = 30f, JumpForce = 200f, Sensitivity = 70f;
    bool jumpFlag = true; // to jump from surface only

    CharacterController character;
    Rigidbody rb;
    Vector3 moveVector;
    Vector2 keyboardMovement;
    Vector2 movement;

    Transform Cam;
    float yRotation;

    void Start()
    {
        character = GetComponent<CharacterController>();
        rb = GetComponent<Rigidbody>();
        Cam = Camera.main.GetComponent<Transform>();

        Cursor.lockState = CursorLockMode.Locked; // freeze cursor on screen centre
        Cursor.visible = false; // invisible cursor
    }

    void Update()
    {
        // camera rotation
        Vector2 mouse = DesktopDemoInput.ReadMouseDelta();
        float xmouse = mouse.x * Time.deltaTime * Sensitivity;
        float ymouse = mouse.y * Time.deltaTime * Sensitivity;
        transform.Rotate(Vector3.up * xmouse);
        yRotation -= ymouse;
        yRotation = Mathf.Clamp(yRotation, -85f, 60f);
        Cam.localRotation = Quaternion.Euler(yRotation, 0, 0);

        movement = DesktopDemoInput.ReadMovement(ref keyboardMovement);
        if (((Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) ||
             (Gamepad.current != null && Gamepad.current.buttonNorth.wasPressedThisFrame)) && jumpFlag == true)
            rb.AddForce(transform.up * JumpForce);
    }

    void FixedUpdate()
    {
        // body moving
        moveVector = transform.forward * MoveSpeed * movement.y +
            transform.right * MoveSpeed * movement.x +
            transform.up * rb.linearVelocity.y;
        rb.linearVelocity = moveVector;

        
    }
    
    private void OnTriggerStay(Collider other)
    {
        jumpFlag = true; // hero can jump
    }

    private void OnTriggerExit(Collider other)
    {
        jumpFlag = false;
    }

}
