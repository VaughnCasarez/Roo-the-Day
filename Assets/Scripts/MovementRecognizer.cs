using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using PDollarGestureRecognizer;
using UnityEngine.Events;

public class MovementRecognizer : MonoBehaviour
{
    public XRNode inputSource;
    public InputFeatureUsage<bool> inputButton = CommonUsages.triggerButton;
    public float inputThreshold = 0.1f;
    public Transform movementSource;

    public float newPositionThresholdDistance = 0.05f;
    public GameObject debugCubePrefab;

    public bool creationMode = true;
    public string newGestureName;

    public float recognitionThreshold = 0.85f;

    public float minimumGestureDistance = 0.30f;
    public float maximumGestureDistance = 1.20f;

    [SerializeField] private TextAsset[] gestureXmlFiles = new TextAsset[0];

    [System.Serializable]
    public class UnityStringEvent : UnityEvent<string> { }

    public UnityStringEvent OnRecognized;

    private List<Gesture> trainingSet = new List<Gesture>();

    private bool isMoving = false;
    private const string SPELLS_DIRNAME = "Spells";

    private List<Vector3> positionsList = new List<Vector3>();

    // Store the wand's rotation at each recorded point so spells can use
    // the direction the wand was facing during the gesture.
    private List<Quaternion> rotationsList = new List<Quaternion>();

    private List<GameObject> debugCubes = new List<GameObject>();

    void Start()
    {
        foreach (TextAsset gestureXml in gestureXmlFiles)
        {
            if (gestureXml == null)
            {
                Debug.LogWarning("A gesture XML file is not assigned.", this);
                continue;
            }

            trainingSet.Add(GestureIO.ReadGestureFromXML(gestureXml.text));
        }
    }

    void Update()
    {
        InputDevice device =
            InputDevices.GetDeviceAtXRNode(inputSource);

        device.TryGetFeatureValue(
            inputButton,
            out bool isPressed
        );

        if (!isMoving && isPressed)
        {
            StartMovement();
        }
        else if (isMoving && !isPressed)
        {
            EndMovement();
        }
        else if (isMoving && isPressed)
        {
            UpdateMovement();
        }
    }

    void StartMovement()
    {
        ClearDebugCubes();

        Debug.Log("Start Movement");

        isMoving = true;

        positionsList.Clear();
        rotationsList.Clear();

        positionsList.Add(
            movementSource.position
        );

        rotationsList.Add(
            movementSource.rotation
        );

        SpawnDebugCube();
    }

    void UpdateMovement()
    {
        Vector3 lastPosition =
            positionsList[positionsList.Count - 1];

        float distanceFromLastPoint =
            Vector3.Distance(
                movementSource.position,
                lastPosition
            );

        if (
            distanceFromLastPoint
            > newPositionThresholdDistance
        )
        {
            positionsList.Add(
                movementSource.position
            );

            rotationsList.Add(
                movementSource.rotation
            );

            SpawnDebugCube();
        }
    }

    void EndMovement()
    {
        Debug.Log("End Movement");

        isMoving = false;

        if (positionsList.Count < 2)
        {
            Debug.Log("Not enough points recorded.");
            return;
        }

        float gestureDistance = 0f;

        for (int i = 1; i < positionsList.Count; i++)
        {
            gestureDistance += Vector3.Distance(
                positionsList[i - 1],
                positionsList[i]
            );
        }

        Debug.Log(
            "Gesture Distance: "
            + gestureDistance
        );

        // Reject gestures that are physically too short or too long.
        if (!creationMode)
        {
            if (
                gestureDistance
                < minimumGestureDistance
            )
            {
                Debug.Log(
                    "Gesture rejected: too short."
                );

                return;
            }

            if (
                gestureDistance
                > maximumGestureDistance
            )
            {
                Debug.Log(
                    "Gesture rejected: too long."
                );

                return;
            }
        }

        Point[] pointArray =
            new Point[positionsList.Count];

        for (
            int i = 0;
            i < positionsList.Count;
            i++
        )
        {
            Vector2 screenPoint =
                Camera.main.WorldToScreenPoint(
                    positionsList[i]
                );

            pointArray[i] = new Point(
                screenPoint.x,
                screenPoint.y,
                0
            );
        }

        Gesture newGesture =
            new Gesture(pointArray);

        if (creationMode)
        {
            newGesture.Name =
                newGestureName;

            trainingSet.Add(
                newGesture
            );

            string fileName =
                Application.dataPath
                + "/"
                + SPELLS_DIRNAME
                + "/"
                + newGestureName
                + ".xml";

            GestureIO.WriteGesture(
                pointArray,
                newGestureName,
                fileName
            );

            Debug.Log(
                "Saved gesture: "
                + newGestureName
            );

            ClearDebugCubes();
        }
        else
        {
            Result result =
                PointCloudRecognizer.Classify(
                    newGesture,
                    trainingSet.ToArray()
                );

            Debug.Log(
                result.GestureClass
                + " "
                + result.Score
            );

            if (
                result.Score
                > recognitionThreshold
            )
            {
                Debug.Log(
                    "RECOGNIZED: "
                    + result.GestureClass
                );

                OnRecognized.Invoke(
                    result.GestureClass
                );

                ClearDebugCubes();
            }
            else
            {
                Debug.Log(
                    "Gesture rejected: recognition score too low."
                );
            }
        }
    }

    void SpawnDebugCube()
    {
        if (debugCubePrefab == null)
        {
            return;
        }

        GameObject cube =
            Instantiate(
                debugCubePrefab,
                movementSource.position,
                Quaternion.identity
            );

        debugCubes.Add(cube);
    }

    void ClearDebugCubes()
    {
        foreach (GameObject cube in debugCubes)
        {
            if (cube != null)
            {
                Destroy(cube);
            }
        }

        debugCubes.Clear();
    }

    public Vector3 GetGestureMidpoint()
    {
        if (positionsList.Count == 0)
            return movementSource.position;

        if (positionsList.Count == 1)
            return positionsList[0];

        // Calculate the full length of the drawn gesture.
        float totalLength = 0f;

        for (int i = 1; i < positionsList.Count; i++)
        {
            totalLength += Vector3.Distance(
                positionsList[i - 1],
                positionsList[i]
            );
        }

        // Find the position halfway along the gesture.
        float halfway = totalLength / 2f;
        float traveled = 0f;

        for (int i = 1; i < positionsList.Count; i++)
        {
            Vector3 start = positionsList[i - 1];
            Vector3 end = positionsList[i];

            float segmentLength = Vector3.Distance(start, end);

            if (traveled + segmentLength >= halfway)
            {
                float t = segmentLength > 0f
                    ? (halfway - traveled) / segmentLength
                    : 0f;

                return Vector3.Lerp(start, end, t);
            }

            traveled += segmentLength;
        }

        return positionsList[positionsList.Count - 1];
    }


    public Vector3 GetGestureCenter()
    {
        if (positionsList.Count == 0)
            return movementSource.position;

        Vector3 center = Vector3.zero;

        foreach (Vector3 position in positionsList)
        {
            center += position;
        }

        return center / positionsList.Count;
    }


    public Quaternion GetGestureMidRotation()
    {
        if (rotationsList.Count == 0)
        {
            return movementSource.rotation;
        }

        return rotationsList[
            rotationsList.Count / 2
        ];
    }


    public Quaternion GetGestureLaunchRotation()
    {
        Vector3 viewForward = Camera.main != null
            ? Camera.main.transform.forward
            : movementSource.forward;

        if (positionsList.Count < 3)
            return Quaternion.LookRotation(viewForward);

        Vector3 center = GetGestureCenter();
        Vector3 circleNormal = Vector3.zero;

        // Calculate the direction perpendicular to the circle.
        for (int i = 0; i < positionsList.Count; i++)
        {
            Vector3 a = positionsList[i] - center;
            Vector3 b =
                positionsList[(i + 1) % positionsList.Count] - center;

            circleNormal += Vector3.Cross(a, b);
        }

        // Fall back to player-facing direction if needed.
        if (circleNormal.sqrMagnitude < 0.0001f)
            return Quaternion.LookRotation(viewForward);

        circleNormal.Normalize();

        // Make sure the projectile launches away from the player.
        if (Vector3.Dot(circleNormal, viewForward) < 0f)
            circleNormal = -circleNormal;

        // Blend circle direction with player-facing direction.
        Vector3 launchDirection = (
            circleNormal * 0.3f +
            viewForward * 0.7f
        ).normalized;

        return Quaternion.LookRotation(launchDirection);
    }

}