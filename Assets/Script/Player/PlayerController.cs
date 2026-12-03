using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody2D))]
public class PlayerController : MonoBehaviour
{
    [Header("Input (Input System)")]
    [SerializeField] private InputActionReference moveAction;   // Value / Vector2
    [SerializeField] private InputActionReference jumpAction;   // Button

    [Header("Movement")]
    [SerializeField] private float moveSpeed = 7f;
    [SerializeField] private float groundAcceleration = 90f;
    [SerializeField] private float groundDeceleration = 70f;
    [SerializeField] private float airAcceleration = 30f;
    [SerializeField] private float airDeceleration = 10f;

    [Header("Gravity")]
    [SerializeField] private float gravityScale = 4f;
    [SerializeField] private float fallGravityMultiplier = 1.5f;
    [SerializeField] private float maxFallSpeed = 20f;

    [Header("Jump")]
    [SerializeField] private float jumpForce = 15f;
    [SerializeField] private float doubleJumpForce = 12.5f;
    [SerializeField] private float jumpCutMultiplier = 0.5f;
    [SerializeField] private int maxAirJumps = 1;               // 1 = double jump
    [SerializeField] private float coyoteTime = 0.1f;
    [SerializeField] private float jumpBufferTime = 0.12f;

    [Header("Wall")]
    [SerializeField] private float wallStickTime = 0.15f;       // seconds the player clings to the wall before sliding
    [SerializeField] private float wallSlideSpeed = 3f;
    [SerializeField] private Vector2 wallJumpForce = new Vector2(10f, 13f);
    [SerializeField] private float wallJumpLockTime = 0.15f;

    [Header("Hit")]
    [SerializeField] private Vector2 hitKnockback = new Vector2(6f, 8f);
    [SerializeField] private float hitDuration = 0.4f;

    [Header("Checks")]
    [SerializeField] private Transform groundCheck;
    [SerializeField] private Vector2 groundCheckSize = new Vector2(0.4f, 0.1f);
    [SerializeField] private Transform wallCheck;               // child on the right side of the player
    [SerializeField] private Vector2 wallCheckSize = new Vector2(0.1f, 0.5f);
    [SerializeField] private LayerMask groundLayer;

    private static readonly int IsRunningHash = Animator.StringToHash("IsRunning");
    private static readonly int IsGroundedHash = Animator.StringToHash("IsGrounded");
    private static readonly int VelocityYHash = Animator.StringToHash("VelocityY");
    private static readonly int IsWallSlidingHash = Animator.StringToHash("IsWallSliding");
    private static readonly int DoubleJumpHash = Animator.StringToHash("DoubleJump");
    private static readonly int HitHash = Animator.StringToHash("Hit");

    private Rigidbody2D body;
    private Animator animator;

    private Vector2 moveInput;
    private int facing = 1;
    private int airJumpsLeft;
    private int lastWallJumpSide;   // wall side we last jumped from (0 = none), reset on ground

    private bool isGrounded;
    private bool isTouchingWall;
    private bool isWallSliding;

    private float coyoteCounter;
    private float jumpBufferCounter;
    private float wallLockCounter;
    private float hitCounter;
    private float wallStickCounter;
    private float defaultGravity;

    public bool IsHit => hitCounter > 0f;
    public bool IsDead { get; private set; }
    public bool IsGrounded => isGrounded;
    public bool IsWallSliding => isWallSliding;

    public void SetDead(bool dead)
    {
        IsDead = dead;

        if (dead)
        {
            body.linearVelocity = Vector2.zero;
            jumpBufferCounter = 0f;
        }

        body.simulated = !dead;
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        animator = GetComponent<Animator>();
        defaultGravity = gravityScale;
        body.gravityScale = defaultGravity;
        airJumpsLeft = maxAirJumps;
    }

    private void OnEnable()
    {
        moveAction.action.performed += OnMove;
        moveAction.action.canceled += OnMove;
        jumpAction.action.performed += OnJumpPerformed;
        jumpAction.action.canceled += OnJumpCanceled;

        moveAction.action.Enable();
        jumpAction.action.Enable();
    }

    private void OnDisable()
    {
        moveAction.action.performed -= OnMove;
        moveAction.action.canceled -= OnMove;
        jumpAction.action.performed -= OnJumpPerformed;
        jumpAction.action.canceled -= OnJumpCanceled;

        moveAction.action.Disable();
        jumpAction.action.Disable();
    }

    // ---------- Input events ----------

    private void OnMove(InputAction.CallbackContext ctx)
    {
        moveInput = ctx.ReadValue<Vector2>();
    }

    private void OnJumpPerformed(InputAction.CallbackContext ctx)
    {
        jumpBufferCounter = jumpBufferTime;
    }

    private void OnJumpCanceled(InputAction.CallbackContext ctx)
    {
        // Release early = shorter jump
        if (body.linearVelocity.y > 0f)
        {
            body.linearVelocity = new Vector2(body.linearVelocity.x, body.linearVelocity.y * jumpCutMultiplier);
        }
    }

    // ---------- Update loop ----------

    private void Update()
    {
        UpdateChecks();
        UpdateTimers();
        HandleJump();
        UpdateAnimator();
    }

    private void FixedUpdate()
    {
        ApplyHorizontalMovement();
        ApplyGravityAndFallLimit();
    }

    private void UpdateChecks()
    {
        bool touchingGround = Physics2D.OverlapBox(groundCheck.position, groundCheckSize, 0f, groundLayer);

        // Moving up fast = we just left the ground, so don't count it as grounded
        isGrounded = touchingGround && body.linearVelocity.y <= 0.1f;
        isTouchingWall = Physics2D.OverlapBox(wallCheck.position, wallCheckSize, 0f, groundLayer);

        if (isGrounded)
        {
            coyoteCounter = coyoteTime;
            airJumpsLeft = maxAirJumps;
            lastWallJumpSide = 0;
        }

        bool pressingTowardWall = moveInput.x * facing > 0.1f;
        bool isSameWallAsLastJump = facing == lastWallJumpSide;

        // on the wall = cling first (wallStickTime), then slide
        isWallSliding = isTouchingWall && !isGrounded && pressingTowardWall
                        && body.linearVelocity.y <= 0.1f && !IsHit && !IsDead && !isSameWallAsLastJump;

        if (isWallSliding)
        {
            wallStickCounter -= Time.deltaTime;
        }

        // refill only after leaving the wall or touching the ground (so tapping can't re-stick)
        if (!isTouchingWall || isGrounded)
        {
            wallStickCounter = wallStickTime;
        }
    }

    private void UpdateTimers()
    {
        float dt = Time.deltaTime;

        coyoteCounter -= dt;
        jumpBufferCounter -= dt;
        wallLockCounter -= dt;
        hitCounter -= dt;
    }

    private void HandleJump()
    {
        bool wantsToJump = jumpBufferCounter > 0f && !IsHit && !IsDead;

        if (wantsToJump)
        {
            if (isWallSliding)
            {
                WallJump();
            }
            else if (coyoteCounter > 0f)
            {
                GroundJump();
            }
            else if (airJumpsLeft > 0)
            {
                AirJump();
            }
        }
    }

    // ---------- Jumps ----------

    private void GroundJump()
    {
        body.linearVelocity = new Vector2(body.linearVelocity.x, jumpForce);
        jumpBufferCounter = 0f;
        coyoteCounter = 0f;
        isGrounded = false;
    }

    private void AirJump()
    {
        body.linearVelocity = new Vector2(body.linearVelocity.x, doubleJumpForce);
        airJumpsLeft--;
        jumpBufferCounter = 0f;
        animator.SetTrigger(DoubleJumpHash);
    }

    private void WallJump()
    {
        lastWallJumpSide = facing;
        Flip(-facing);
        body.linearVelocity = new Vector2(facing * wallJumpForce.x, wallJumpForce.y);
        wallLockCounter = wallJumpLockTime;
        airJumpsLeft = maxAirJumps;
        jumpBufferCounter = 0f;
    }

    // ---------- Physics ----------

    private void ApplyHorizontalMovement()
    {
        if (!IsHit && !IsDead && wallLockCounter <= 0f)
        {
            bool hasInput = Mathf.Abs(moveInput.x) > 0.1f;
            float targetSpeed = hasInput ? moveInput.x * moveSpeed : 0f;

            float acceleration;
            if (isGrounded)
            {
                acceleration = hasInput ? groundAcceleration : groundDeceleration;
            }
            else
            {
                acceleration = hasInput ? airAcceleration : airDeceleration;
            }

            float newX = Mathf.MoveTowards(body.linearVelocity.x, targetSpeed, acceleration * Time.fixedDeltaTime);
            body.linearVelocity = new Vector2(newX, body.linearVelocity.y);

            if (hasInput)
            {
                Flip(moveInput.x > 0f ? 1 : -1);
            }
        }
    }

    private void ApplyGravityAndFallLimit()
    {
        bool isSticking = isWallSliding && wallStickCounter > 0f;
        float velocityY = body.linearVelocity.y;

        if (isSticking)
        {
            body.gravityScale = 0f;
            body.linearVelocity = new Vector2(body.linearVelocity.x, 0f);
        }
        else
        {
            body.gravityScale = velocityY < 0f ? defaultGravity * fallGravityMultiplier : defaultGravity;

            float lowestSpeed = isWallSliding ? -wallSlideSpeed : -maxFallSpeed;
            if (velocityY < lowestSpeed)
            {
                body.linearVelocity = new Vector2(body.linearVelocity.x, lowestSpeed);
            }
        }
    }

    private void Flip(int direction)
    {
        if (direction != facing)
        {
            facing = direction;
            Vector3 scale = transform.localScale;
            scale.x = Mathf.Abs(scale.x) * facing;
            transform.localScale = scale;
        }
    }

    // ---------- Hit ----------

    public void TakeHit(Vector2 sourcePosition)
    {
        if (!IsDead)
        {
            hitCounter = hitDuration;
            float direction = Mathf.Sign(transform.position.x - sourcePosition.x);
            body.linearVelocity = new Vector2(direction * hitKnockback.x, hitKnockback.y);
            animator.SetTrigger(HitHash);
        }
    }

    // ---------- Animation ----------

    private void UpdateAnimator()
    {
        // coyote time keeps the animator from flickering on tile seams
        bool animGrounded = isGrounded || coyoteCounter > 0f;
        bool isRunning = animGrounded && Mathf.Abs(body.linearVelocity.x) > 0.1f;

        animator.SetBool(IsRunningHash, isRunning);
        animator.SetBool(IsGroundedHash, animGrounded);
        animator.SetFloat(VelocityYHash, body.linearVelocity.y);
        animator.SetBool(IsWallSlidingHash, isWallSliding);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.green;
        if (groundCheck != null)
        {
            Gizmos.DrawWireCube(groundCheck.position, groundCheckSize);
        }

        Gizmos.color = Color.cyan;
        if (wallCheck != null)
        {
            Gizmos.DrawWireCube(wallCheck.position, wallCheckSize);
        }
    }
}