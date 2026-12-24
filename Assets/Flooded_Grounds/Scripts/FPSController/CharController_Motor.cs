using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class CharController_Motor : MonoBehaviour {

	public float speed = 10.0f;
	public float sensitivity = 30.0f;
	public float WaterHeight = 15.5f;
	CharacterController character;
	public GameObject cam;
	float moveFB, moveLR;
	float rotX, rotY;
	public bool webGLRightClickRotation = true;
	float gravity = -9.8f;


	void Start(){
		//LockCursor ();
		character = GetComponent<CharacterController> ();
		character.stepOffset = 0.75f;
		character.slopeLimit = 55.0f;
		character.skinWidth = 0.08f;
		character.minMoveDistance = 0.0f;
		if (Application.isEditor) {
			webGLRightClickRotation = false;
			sensitivity = sensitivity * 1.5f;
		}
	}


	void CheckForWaterHeight(){
		if (transform.position.y < WaterHeight) {
			gravity = 0f;			
		} else {
			gravity = -9.8f;
		}
	}



	void Update(){
		Keyboard keyboard = Keyboard.current;
		Mouse mouse = Mouse.current;
		moveFB = keyboard == null ? 0f :
			((keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f)) * speed;
		moveLR = keyboard == null ? 0f :
			((keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f)) * speed;

		Vector2 mouseDelta = mouse == null ? Vector2.zero : mouse.delta.ReadValue();
		rotX = mouseDelta.x * sensitivity * 0.02f;
		rotY = mouseDelta.y * sensitivity * 0.02f;

		//rotX = Input.GetKey (KeyCode.Joystick1Button4);
		//rotY = Input.GetKey (KeyCode.Joystick1Button5);

		CheckForWaterHeight ();


		float verticalVelocity = character.isGrounded ? -2.0f : gravity;
		Vector3 movement = new Vector3 (moveFB, verticalVelocity, moveLR);



		if (webGLRightClickRotation) {
			if (mouse != null && mouse.leftButton.isPressed) {
				CameraRotation (cam, rotX, rotY);
			}
		} else if (!webGLRightClickRotation) {
			CameraRotation (cam, rotX, rotY);
		}

		movement = transform.rotation * movement;
		character.Move (movement * Time.deltaTime);
	}


	void CameraRotation(GameObject cam, float rotX, float rotY){		
		transform.Rotate (0, rotX * Time.deltaTime, 0);
		cam.transform.Rotate (-rotY * Time.deltaTime, 0, 0);
	}




}
