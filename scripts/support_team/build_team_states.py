"""Build a support team's per-state takes from its per-object AssetStudio exports.

Every crew member was exported with the same set of clips (her native idle and the donor Doll
clips). For each state the crew play their clip a little out of step, the props either play
their native idle or ride their carrier, and the result is baked into one take. A transition
(a state with "between") is built instead from the poses of the two states it joins.

    blender --background --factory-startup --python build_team_states.py --
        <spec.json> <work_dir> [--first] [<state>...]

prepare_team.py runs it as its `states` step. Naming states after <work_dir> bakes only those. The
Idle state is written with the meshes as <team>_default.fbx, the body the Unity bake builds the
prefab from. Every other state is written as <team>_<state>.fbx with the armatures only, so its
clip binds to the same bone paths. A "motion" empty under the team root carries the team's
travel (see "travel").

--first poses every state on its first frame only, to check where the crew and props start
before the takes are worked out. It writes no FBX and builds no transition. Its review file sits
beside the spec's "review" as <review>_first.blend, each state held on its first frame for ten
frames under its own marker, and side and front PNGs of each state go into <out_dir>/first.

The spec is teams/<team>/states.json. Its paths are relative to <work_dir>, so the spec in the
repository holds no machine's paths. Bones are named as on the GFL2 crew rig (Root_M, Hip_L and
so on). Every option:

    team             the asset name, which prefixes every output and the props' armatures
    out_dir          where the FBXs go
    review           a .blend written at the end with every state back to back, for checking
    preview          true renders side and front PNGs of each state into <out_dir>/preview
    members          the crew's exports, one FBX each
    promote_root     true for a crew whose exports carry the skeleton's top transform as an
                     armature object named "root" rather than as a bone: it becomes a "root"
                     bone, on which a member's place is read and keyed, and the armature takes
                     the name of the object above it
    props            the props' exports, whose armatures are named <team>_<file stem>
    extra_sources    exports from other GFL2 scenes (the ult), read as references by file stem
    donor_prefix     an armature name prefix. Every member plays a clip from the import made for
                     the armature it names (an extra source exported with the donor clips), where
                     that import has the clip, in place of her own import of it
    texture_dirs     folders whose PNGs colour the review's materials
    visor_alpha      true draws the crew's see-through helmet parts (a material named
                     "helmet_ubertrans") in the review as clear tinted glass
    crew             the members' armature names (their file stems)
    prop_names       the props' armature names
    formation_clip   per member, her native idle: its first frame gives her place in the team
    prop_idle        per prop, its native idle
    prop_idle_unscaled  props whose native idle loses its bone scale keys. GFL2 can show a
                     weapon enlarged in its idle scene alone, and the same weapon at its own
                     size everywhere else would grow and shrink across the transitions
    spine_bone       the bone a slung prop rides unless it names one, and the bone whose
                     direction gives a member's facing for "facing" and "ground"
    prop_materials   name prefixes of the props' materials, coloured in the review from the
                     texture named "<material>_d"
    coat             a long coat that donor clips leave still:
        chains       per side, [bone, "front" | "side" | "back"] for each chain's root bone. A
                     clip that leaves the first chain's bone unkeyed is a donor clip
        follow       per position, [share of the thigh's swing taken going forward, going back]
        parent       the bone the chains hang from, in whose frame the swing is measured
    split            cuts that move loose pieces of a prop's mesh off a bone they share onto a
                     bone of their own, so a state can place them apart. GFL2 builds a weapon
                     from loose pieces, each on one bone, and several pieces can share one.
                     prop_cuts.py holds the rule, which render_weapon.py's fold reads too:
        prop, from, bone   the prop armature, the bone the pieces are weighted to, and the bone
                     they move onto: new, a child of "from" at rest, so it plays every GFL2 take
                     as "from" does, or one the prop already has, which takes them as they are
        below, above        pieces lying wholly below or above this, in metres along "axis"
        mid_below, mid_above  pieces whose centre lies below or above it
        axis         the prop's own axis at rest the cut measures along (0, 1, 2 for X, Y, Z,
                     Y by default)
        y_below      leaves out any piece reaching this high on Y
        head         "top" puts a new bone's head at the middle of the pieces' top 3 cm on Y, a
                     hinge for a part that folds, and otherwise at their centre
    markers          empties hung on a prop's bone that ride every take, so the Unity bake can
                     hang a skill point on one: name, prop, bone, and "at" (the prop armature's
                     space at rest)
    states           the states, in order. The cuts are made first, so a state names the new
                     bones as any other

A state:

    name             the state, and the FBX's suffix in lower case
    native           the crew keep their clips' own root placement ("place": "native") by default
    loop             the clips repeat, each member running "offset" frames ahead
    length           the take's length in frames, unless "pingpong" or "length_from" sets it
    length_from      the member whose clip span (and offset) gives the length
    pingpong         with "loop", every clip plays the length_from member's span forwards and
                     then backwards, so a held pose that is not a cycle loops without a jump
    in_place         every member's root bone stays on her formation spot (a donor run travels
                     on it)
    travel           a member whose Root_M ground travel moves onto the motion empty, every
                     member held in place relative to it, so the Unity import takes the travel
                     as root motion from the motion node
    idle_hair        each member's hair chains (under Head_M) hold her native idle's first
                     frame, where a donor clip leaves them in a bind pose that cuts the face
    lower_knees      a share (0 to 1) of each donor-clip thigh's forward swing taken back, so
                     the knees rise no higher than the coat can follow
    anchor           {prop, ref, frame}: the turn and shift that take the prop from where the
                     extra source "ref" has it at "frame" (1 by default) to where its native
                     idle has it at frame 1. A member placed "anchor" is carried by it, so a
                     weapon that stands on the ground keeps its place between states and the
                     crew keep theirs round it
    crew             per member, what she plays:
        clip         the clip
        of           the member whose clip it is (the crew share one rig), herself by default
        range        [first, last] frames of it, or the whole clip
        offset       frames she runs ahead (loop) or starts late, so the crew are out of step
        place        "formation" (default unless native): her root on her formation spot plus
                     the clip's own travel unless in_place, facing the team's way. "shift": the
                     clip's own motion and facing, moved to start on her formation spot (a take
                     from another scene). "anchor": the whole take carried by the state's
                     anchor. "native": as the clip has it
        nudge        [x, y] metres in the team's frame: with "anchor", added to the carry, for a
                     member who touches no anchored prop, and with "formation" or "shift", her
                     spot moved that far
        upper        {clip, frame, from, of}: the bones under "from" (one bone or a list,
                     Spine1_M by default) hold that clip's pose at that frame for the whole
                     take, "of" taking the clip from another member. A list of holds is applied
                     in order, so a later hold wins on the bones both name
        sway         {bone, child, hand, frame, hang, scale | swing, bend, bend_swing}: an arm
                     held by "upper" swung forward and back with the donor's run. "bone" to
                     "child" is the upper arm, turned about her side axis (read off "frame",
                     Chest_M by default) to "hang" degrees forward of straight down (10) plus
                     "scale" (0.25) of the donor arm's swing about its mean, or the donor's
                     swing paced to an amplitude of "swing" degrees either way. With "hand" the
                     elbow keeps "bend" degrees (20), deeper by up to "bend_swing" (10) as the
                     arm swings forward
        raise        {shoulder bone: degrees}: upper arms swung forward about her side axis
        open         {elbow bone: degrees}: elbows opened, so held hands move out from the body
        breathe      {bones, scale}: a held pose laid over with her native idle, each named bone
                     turning from the held pose as it turns from the idle's first frame, by
                     "scale" (1). Rotation only, so she keeps her spot. The state's "length"
                     sets how much of the idle plays
        spine_twist  degrees her spine turns about the vertical for the whole take, shared over
                     Spine1_M, Spine2_M and Chest_M. Her neck and head and her right upper arm
                     turn back by as much, so her face and right arm keep their aim, unless
                     "keep_aim" is false
    props            per prop, one of:
        "idle"       it plays its native idle, in step with a pingpong when there is one
        follow       {follow: member, prop_ref, range, bones}: keyed frame by frame where the
                     extra source <prop_ref> has it over that range, moved as the member's
                     placement moved her. The bones named in "bones" play the reference's own
                     take too, and the rest hold the prop's native idle at frame 1
        match        {carrier, bone (Wrist_R by default), match: {prop_ref, carrier_ref,
                     frame, offset}}: held on the carrier's bone as the reference holds it at
                     that frame, moved "offset" metres in its own space. "idle:<name>" names the
                     team's own prop or member in its native idle. A "grips_ref" (as a sling
                     takes it) puts the carrier's other hand on it, both hands when "bone" is
                     no wrist, or the hands "sides" names
        ground       {carrier, ground: {distance, angle, pivot, lid, lid_bone}}: stood on the
                     ground "distance" metres from her root, "angle" degrees round from her
                     facing (positive to her left), its +Z towards her and +Y up, with "pivot"
                     (its own space, the origin by default) on that spot. "lid" opens
                     "lid_bone" that many degrees about the bone's head along X. Placed once,
                     at the first state that grounds it, and kept there in later ones
        otherwise    slung on the carrier, placed at frame 1 in her frame (x right, y back,
                     z up, the team facing -Y):
            carrier, bone   who carries it and on which bone (spine_bone by default)
            at              where it goes, from her root or from "from_bone"'s head
            from_bone       the bone "at" is measured from
            pivot           the point of the prop (its own space) that goes to "at", in place
                            of its mesh's centre
            rot             a full turn (degrees, XYZ) from its own axes, for a prop whose long
                            axis alone does not fix how it is held
            dir, flip       without "rot", the way its long axis points, and that reversed
            facing          "at" and the turn are taken in the carrier's own facing at frame 1
                            rather than the team's
            steady          keyed frame by frame, taking only this share of the bone's turn
                            since frame 1, so a donor run's chest sway is not copied in full.
                            Without it a Child Of constraint holds the prop rigidly
            tilt            degrees (XYZ, her frame) turning the placed prop and its grips about
                            "at", so a lean can be tried without working the grips out again
            ride            {at, rot}: placed in the ride bone's own frame at frame 1 instead,
                            so a carry worked out in one state sits the same on her in a state
                            whose pose differs. Takes no "tilt", and its grips are in the
                            prop's space
            idle_pose       prop bones posed as its native idle has them at frame 1
            fold            [{bone, about, angle, axis, keep}]: a bone turned "angle" degrees
                            about "axis" (X by default) through "about" (the prop's space at
                            rest), the bones in "keep" held where they were, so a part folds
                            for the carry while its child stays put
            grips           per side ("L", "R"), where her hand goes, kept in the prop's space:
                            a point from "at" in her frame, or {at, fingers, thumb | palm} with
                            the way the knuckles point ("forearm" carries on along the forearm)
                            and the way the thumb side or the palm faces. "pole" is where the
                            elbow bends towards, from "at"'s origin. "hinge": true rolls the
                            upper arm first, so the forearm folds the way the rig's elbow folds
                            at rest, where the IK's shortest turn leaves the roll to chance.
                            "twist_limit" (degrees) turns the hand about its knuckles by the
                            least that keeps the forearm's twist within it, and gives the
                            forearm's twist bone half the roll, so the wrist is not wrung.
                            "close" {clip, frame, of, weight} turns the hand's fingers "weight"
                            (1) of the way to how that clip has them at that frame, a hand
                            closed round something, so the hand grips what it holds. "flat"
                            (degrees) lays the fingers straight and side by side instead, bent
                            that far at the knuckles, for a palm on a box's side with the
                            fingers over onto its face
            grip_space      "prop": the grips are given in the prop's own space, as read off
                            another state's carry
            grips_ref       {prop_ref, carrier_ref, frame, sides, shift, elbow_push, close,
                            hinge}: each wrist's whole placement and elbow read from a reference
                            scene at a frame, "idle:<name>" naming the team's own prop or member
                            in its native idle, for the hands "sides" names (both by default).
                            "shift" moves a hand along the prop (its own space), "elbow_push"
                            moves an elbow's bend target (the team's frame), and "close" and
                            "hinge" are as for "grips"
        with any rule but "idle", single bones of the prop can go their own way after it is
        placed:
            bone_sling      {bone: how}: the bone carried on a crew member's bone as a sling
                            carries a whole prop: "carrier", "bone" (spine_bone by default),
                            "at" from "from_bone"'s head (root by default) in the team's frame
                            at frame 1, "rot" (degrees, XYZ) from the bone's own axes and
                            "pivot" in the prop's space. "along" [low, high] tilts it with the
                            line between two of her bones, and "at_spine" [across, out, up]
                            measures "at" along that line instead, so it keeps its place on her
                            back however far a state leans her. "local" takes "at" and "rot" in
                            the ride bone's own frame, read off the rig. "as" {bone, holder,
                            wrist, frame, from, from_axis, to, to_axis} holds it as the team's
                            idle has "holder" hold another bone of the prop, the line "from"
                            "from_axis" set along "to" "to_axis". "turn" (degrees, XYZ, its rest
                            axes) with "shift" (metres, the prop's rest frame) is a constant
                            pose on its parent instead, and "stay" holds it at its rest on the
                            prop while its parent is carried elsewhere. "grips" puts the
                            carrier's hands on the part as a sling's grips do, given in the
                            prop's own space at rest
            bone_match      {bone: {carrier, bone, frame}}: the prop's bone held on the
                            carrier's bone as the team's idle holds it at that frame
            hide            {bone: frame}: the bone shrunk away from that frame of the state
            spins           {bone: {axis, dps}}: the bone turned from its pose about its own
                            "axis" (Y) at "dps" degrees a second (1080) for the whole take

A transition's take runs from one built state's last frame to the next one's first, so a
cross-fade does not slide the crew or fly the props. build_transition's docstring describes how
each option moves her. The states it reads are built in the same run, and naming it builds them:

    name, length     as for a state, and the length must be given
    between          [<from>, <to>], the two states it joins
    crew             per member:
        keys         [{at, pose, of, turn, shift, steps}]: poses at shares of the take, "pose"
                     "from", "to" or [<state>, <frame> | "end"], "of" a crewmate's pose where she
                     stands in it, turned "turn" degrees about her feet or moved "shift" metres
                     across the ground. "steps" counts the steps that bring her to the key.
                     For a pose no clip has: "feet" {<side>: [forward, left]} moves a foot in
                     metres along her facing, "heel" {<side>: degrees} raises a heel about its
                     toes, "toe" {<side>: degrees} turns a foot out from her facing, "elbows"
                     {<side>: degrees} bends an elbow that much more, and "lower" drops her hips
                     by metres over planted feet. "lift" (metres, or {<side>: metres}) sets how
                     high the steps that bring her to the key lift a foot, and "arc" {<side>:
                     [forward, left]} bows that foot's way out by metres at mid-step, round the
                     planted foot. "arms" (a pose as "pose") takes her arms and hands alone from
                     another pose ("arms_of" a crewmate's), turned from her chest as that pose
                     has them, or from her hips with "arms_frame": "hips", and "arms_mix" (1)
                     takes them only that share of the way there
        move         [<start>, <end>]: short for keys from the one end to the other
        stride, steps, still, overlap   key-to-key steps: as many as strides of "stride"
                     metres (0.5) cover, or "steps" per foot, a foot with less than "still"
                     metres (0.03) to go left planted, each step's slot overlapping the next by
                     "overlap" (0.25)
        lift, crouch metres a key-to-key step lifts its foot (0.08) and her hips sink while she
                     steps (0.05)
        coat         true turns the coat's chains with how far the leg IK moved her thighs
        walks        [{from, to, steps, ...}]: a planned walk from one key to another, which
                     needs a key at each end. Its timing and shape: "settle" (0.6), "accel"
                     (0.3), "turn_in", "turn_out" (0.35 each), "turn_end" (1.0), "face" (false
                     keeps her own facing), "lead" (the first foot), "first" (0.8) and "closing"
                     (0.6) for the first and last steps' time in the air, "turn" (0.25 metres a
                     radian), "vary" (0.1), "stride" (0.42), "lift" (0.06), "track" (0.04),
                     "width" (metres between her feet mid-walk), "level" (metres her hips may
                     rise above the keys' own height), "roll" ([25, 15] degrees toe-off and heel
                     strike) and "pivot" (20 degrees). Off unless given: "stride_speed" (an
                     exponent) lengthens her steps with her speed, short setting off and
                     stopping, "sway" (metres) carries her hips over the foot bearing her weight,
                     and "toe_out" (degrees) points her feet along her heading, turned out that
                     far, rather than as the start key points them
            clip            a run played from her clips instead of stepped: "start", "loop"
                            ("cycles" times) and "stop" in turn (a lone "loop" without the
                            others), "start" from its frame "start_frame". "step_path" (needed)
                            {corners: [{point, u, foot}], smooth_momentum, bank_deg} takes her
                            on straight legs from the start key through each corner's world
                            [x, y] "point" to the end key, turning only within the corner's "u"
                            [first, last] frames of the clips, at the clips' own root speed
                            ("smooth_momentum") or else the planted foot's, scaled on each leg
                            to its length, and leaning "bank_deg" degrees into a turn. Without
                            smooth_momentum she turns about the corner's planted "foot" ("L").
                            "blend_in" (0.08) and "blend_out" (0.10) blend from the start key's
                            pose and into the end key's. "keep_arms" (true) holds her arms as
                            the "arms" end has them ("to", or else "from"). "torso_amp" and
                            "leg_amp" (1) keep that share of the clips' own spine and leg turns,
                            whole again over "stop", and "arms_level" (without keep_arms) keeps
                            the clips' arms at their angle to a level body as her spine stands.
                            "lower_knees" takes back a share of each thigh's forward swing, and
                            "ground_pin" (metres) keeps her lower ankle no lower than that until
                            "stop". "lock_left_hand" (without keep_arms) holds her left hand on
                            her right as the end key has it, or as "grip_clip" has it at
                            "grip_frame" (its first) easing back over "stop"
        bend         {degrees, hip, window}: her spine bent forward from the waist, with optional
                     "hip" (degrees) anterior pelvic tilt applied before leg IK so the pelvis hinges
                     forward cleanly into a deep lunge or crouch
        look         {at: [<prop>, <bone>], window, limit, level}: neck and head turned towards
                     where the second state has that bone, up to "limit" degrees (70), about the
                     vertical only with "level"
        twist        {degrees, window, side | toward}: her spine turned about the vertical,
                     "side" 1 or -1, or towards a [<prop>, <bone>] of the second state, the side
                     chosen once as the turn begins. A list of them turns her in each window in
                     turn
        hands        {prop, bone, until, release, sides, slide, wrap, fingers}: her hands kept
                     on a prop's bone as the first state holds it, letting go over [until,
                     release] or per side ("sides"), sliding along the part over the "slide"
                     window and closing round it over "wrap". "fingers": "from" keeps the first
                     state's closed fingers. "keep_turn" keeps a hand's turn of more than a
                     quarter going round the way it went the frame before. "elbow_out" bends
                     the elbows down and out while the hands hold, "body" aiming them from her
                     shoulders (out, down, a little back) rather than from the pose's elbows, and
                     [out, up, ahead] metres from her shoulder aiming them there. "via"
                     {<side>: [out, up, ahead]} swings a letting-go hand through that point
        grab         {prop, hands: {<side>: [<bone>, <share>]}, window, fingers, keep_turn}:
                     her hands put on points of the placed prop, a share of the way from the
                     bone's head to the part's far end, or a grip given outright ({bone, at,
                     fingers, palm, pole, flat}, the prop's space at rest, as a carry's grips
                     are) for a part that is no rod. A list takes hold of one part after another.
                     "fingers" "from" closes the hands as the first state has them, or as the
                     pose [<state>, <frame>] has them. "elbow_out" as for "hands". "via"
                     ([out, up, ahead] from her shoulder) takes the hand through that point as
                     the grab rises, or through each point of a list of them in turn.
                     "wrist_limit" (degrees, 45) is how far a hand on a grip given outright may
                     bend off its forearm. "slide_to" (another grip given outright on the
                     same part) lets go by sliding the hand along the part to that grip, for a
                     regrip the next grab takes over, not back towards the pose's own hand,
                     lifted off the part by "slide_lift" (metres) half-way to pass another hand.
                     "clear" (metres) keeps the hand's way that far out of her body (BODY).
                     With anatomy a grip given outright also swings the elbow round to where
                     the grip asks no more of the arm than its joints allow, and "elbow_clear"
                     (metres) steers the elbow, and the middle of each arm bone, to keep that
                     much more than 0.16 m from the line of her spine (Root_M to Neck_M)
        hang         {window, elbow, ahead, route}: her arms hang towards the ground, elbows
                     "elbow" degrees bent and "ahead" degrees forward of straight down, while
                     she is bent over. "route" (metres) takes each hand on its way about the
                     shoulder, that far out of her body, instead of mixing the arms joint by
                     joint
        flat_hands   {window, sides, degrees}: her hands laid flat over "window" once any grab
                     has set her arms, the fingers straight and side by side and bent "degrees"
                     (12) at the knuckles, both hands unless "sides" names them
        anatomy      true moves her limbs as joints move: elbows and knees fold about their own
                     hinges within their limits, the shoulder blade follows a raised arm, the
                     forearm's twist bone carries a hand's roll and the wrist and ankle bend
                     within their ranges, a moving hand swings round her shoulder, and a stepping
                     knee hinges over the way its foot points. Her hands then take no
                     "keep_turn" or "wrist_limit", which the build refuses
        easing       her ease between keys and over windows: cubic by default, "quintic" (no
                     jump in acceleration at either end) or "gentle" (between the two)
        dynamics     {weight, spine, coat, head_lead, head_lead_frames}, each faded out at the
                     take's ends: "weight" (a share) shifts her hips over the standing foot as
                     she steps between keys, "spine" (true or {f, zeta, share, max_deg}: 3.6 Hz,
                     0.82, 0.55, 10 degrees) lets her chest lag her pelvis's turns as a damped
                     spring, "coat" (true or {f, zeta}: 2.8 Hz, 0.62) lets the coat's bones lag
                     as springs, and "head_lead" (a share) turns her head ahead into the facing
                     she will have "head_lead_frames" (7) frames on
        smooth       true or {sigma, radius} (1.2 and 3 frames): her spine, neck, head, coat and
                     arms smoothed over time once the take is solved, the spine and each arm
                     only while no hand holds a prop, and nothing at the take's ends
        breathe      {bones, scale, fade, offset}: her native idle laid over the take as a
                     state's "breathe" lays it, by "scale" (0.6), faded in and out over "fade"
                     frames (20) at the ends, and run "offset" frames on. "bones" are her spine,
                     chest, neck and head unless given
        A window of bend, look, twist, grab, hang or flat_hands is two shares (rising and
        settling again) or four (rising, holding and falling). Every other window is a start
        and an end share, eased from the one end to the other.
    props            per prop, {window, bones, easing, <rule>}: the object goes from end to end
                     over "window", and "bones" gives a bone (and those under it) its own rule.
                     "easing" is as a member's. A rule:
        carrier, bone  rides her bone (Chest_M by default), its hold changing over "window"
        path         [[<share of the take>, <share of the way>], ...] in place of "window"
        lands        with a carrier, goes from her hold to where the second state has it
        clear        {of, by, fade}: a landing part pushed out flat from her torso until its
                     long axis keeps "by" metres from her spine, faded in over "fade"
        phases       [{until, ...}]: rules in turn, each until its "until". "place" "from" or
                     "to" holds an end's placement, "hide" shrinks it away, "ride" ({at, rot})
                     on a "carrier" phase puts it on her bone at a placement of its own, blended
                     in over "blend" (0.05, a rifle slung on her back), "opens" goes from
                     the phase before to the second state's placement, a "carrier" ("bone")
                     holds it as it was when the phase began, and with "upright" ("lift"
                     metres) it goes whole on her bone, stood as the second state stands it.
                     "scale_in" grows it from nothing into the second state's placement over
                     the phase, falling "drop" metres (0) as it grows. "hinge" (degrees) turns
                     the bone on its parent about its own "axis" (X), from the hinge of the last
                     phase before that has one ("from_hinge" without one, 0) to this one, over
                     "blend" (the whole phase). "world_path" takes it through world points
                     over the phase, a straight line between two and a spline through more,
                     starting from where the phase found it with "from_prev", turned from
                     "rot" to "rot_to" (degrees, XYZ, the world's axes, its turn as the phase
                     began without "rot") and scaled from "scale" to "scale_to" (1), the bones
                     under it riding it. A part scaled to nothing is hidden
        spins        [{from, to, dps, ramp, ramp_out}]: the bone turned on its parent about its
                     own "axis" (Y) at "dps" degrees a second within each window of shares,
                     eased up over "ramp" (0.04) and down over "ramp_out" (0), and held where
                     it stopped between windows
        spline       with "phases", true takes each run of "ride" phases on one carrier and bone
                     along one Cardinal spline ("tension", 0.45) through their placements, the
                     first held through its phase and each later one reached after its "blend"
                     share and held to its "until", rather than blended from the one to the next
        hide_between true shows it only on the first and last frames
        With no carrier or phases it goes straight from the one placement to the other.

swing_coat is not an option. With "coat" set, every member on a donor clip has her coat chains
swung with her thighs frame by frame: each chain turns about its root by its "follow" share of
the thigh's swing from rest, the forward share while the thigh is ahead of rest and the back share
while it is behind, so the thighs do not pass through the coat.
"""
import json
import math
import os
import re
import sys

import bpy
from mathutils import Euler, Matrix, Quaternion, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from prop_cuts import cut_takes, pieces_of  # noqa: E402

_args = sys.argv[sys.argv.index("--") + 1:]
first_only = "--first" in _args
_args = [a for a in _args if a != "--first"]
spec = json.load(open(_args[0], encoding="utf-8"))
# The spec's paths are relative to the team's work folder (prepare_team.py's --work), passed after
# the spec, so the spec in the repository holds no machine's paths.
_work = _args[1] if len(_args) > 1 else os.path.dirname(os.path.abspath(_args[0]))


def _in_work(path):
    return path if os.path.isabs(path) else os.path.join(_work, path).replace("\\", "/")


for _key in ("out_dir", "review"):
    if spec.get(_key):
        spec[_key] = _in_work(spec[_key])
for _key in ("members", "props", "extra_sources", "texture_dirs"):
    spec[_key] = [_in_work(p) for p in spec.get(_key, [])]
os.makedirs(spec["out_dir"], exist_ok=True)
team = spec["team"]
out_dir = spec["out_dir"]
spine_bone = spec["spine_bone"]
# The bone a transition carries a prop on unless its rule names one. A carry in a state rides the
# spine (spine_bone) like a sling, but a prop passed from hand to hand during a transition goes
# with the chest, which the arms reach from.
transition_carry_bone = "Chest_M"
coat = spec.get("coat")

# Built up as the script runs: each member's formation spot, each grounded prop's placement,
# the reference placements read from the extra sources, and each baked state for the review.
places = {}
grounded = {}
tracks = {}
review = []

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.fps = 60

root = bpy.data.objects.new(team, None)
scene.collection.objects.link(root)
motion = bpy.data.objects.new("motion", None)
scene.collection.objects.link(motion)
motion.parent = root


def fcurves(action):
    for layer in action.layers:
        for strip in layer.strips:
            for bag in strip.channelbags:
                yield from bag.fcurves


# ---- fold the per-object exports into one team ----
def _promote_root(arm, holder, name, added_actions):
    """Turn an armature object named "root", under the empty named for its GFL2 object, into a
    "root" bone. Some GFL2 crews export their skeleton's top transform as the armature object
    rather than as a bone, and a member's place (formation, travel, what she carries) is read and
    keyed on a "root" bone. The armature takes the empty's name (an extra source keeps its own
    `ref_` name) and its place, a "root" bone at its origin becomes the parent of its top bones,
    and its object-level takes move onto that bone."""
    target_name = name if name.startswith("ref_") else holder.name.split(".")[0]
    rest_loc = arm.location.copy()
    rest_rot = arm.rotation_euler.copy()
    holder_loc = holder.location.copy()
    holder_rot = holder.rotation_euler.copy()
    holder.name = f"{holder.name}_holder"
    arm.name = target_name
    if arm.animation_data:
        arm.animation_data_clear()
    arm.parent = root
    arm.matrix_parent_inverse = Matrix.Identity(4)
    arm.location = holder_loc
    arm.rotation_mode = "XYZ"
    arm.rotation_euler = holder_rot
    arm.scale = (1.0, 1.0, 1.0)
    for ch in list(holder.children):
        w = ch.matrix_world.copy()
        ch.parent = arm
        ch.matrix_world = w
    bpy.data.objects.remove(holder, do_unlink=True)
    bpy.context.view_layer.update()

    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    top_bones = [eb for eb in arm.data.edit_bones if eb.parent is None]
    root_eb = arm.data.edit_bones.new("root")
    root_eb.head = Vector((0.0, 0.0, 0.0))
    root_eb.tail = Vector((0.0, 0.8439, 0.0))
    root_eb.roll = 0.0
    for eb in top_bones:
        eb.use_connect = False
        eb.parent = root_eb
    bpy.ops.object.mode_set(mode="OBJECT")

    for act in added_actions:
        head = act.name.split("|", 1)[0]
        if head.split(".")[0] != "root":
            continue
        f0 = int(round(act.frame_range[0]))
        f1 = int(round(act.frame_range[1]))
        if f1 < f0:
            f0 = f1 = 1
        for layer in act.layers:
            for strip in layer.strips:
                for bag in strip.channelbags:
                    loc_fc = {fc.array_index: fc for fc in bag.fcurves if fc.data_path == "location"}
                    rot_fc = {fc.array_index: fc for fc in bag.fcurves if fc.data_path == "rotation_euler"}
                    locs, rots = [], []
                    prev_q = None
                    for f in range(f0, f1 + 1):
                        lx = loc_fc[0].evaluate(f) if 0 in loc_fc else rest_loc.x
                        ly = loc_fc[1].evaluate(f) if 1 in loc_fc else rest_loc.y
                        lz = loc_fc[2].evaluate(f) if 2 in loc_fc else rest_loc.z
                        rx = rot_fc[0].evaluate(f) if 0 in rot_fc else rest_rot.x
                        ry = rot_fc[1].evaluate(f) if 1 in rot_fc else rest_rot.y
                        rz = rot_fc[2].evaluate(f) if 2 in rot_fc else rest_rot.z
                        q = Euler((rx, ry, rz), "XYZ").to_quaternion()
                        if prev_q is not None:
                            q.make_compatible(prev_q)
                        prev_q = q
                        locs.append((f, (lx, ly, lz)))
                        rots.append((f, (q.w, q.x, q.y, q.z)))
                    for fc in [c for c in bag.fcurves if c.data_path in ("location", "rotation_euler", "rotation_quaternion", "scale")]:
                        bag.fcurves.remove(fc)
                    for idx in range(3):
                        nf = bag.fcurves.new('pose.bones["root"].location', index=idx)
                        for f, v in locs:
                            nf.keyframe_points.insert(f, v[idx], options={"FAST"})
                        nf.update()
                    for idx in range(4):
                        nf = bag.fcurves.new('pose.bones["root"].rotation_quaternion', index=idx)
                        for f, v in rots:
                            nf.keyframe_points.insert(f, v[idx], options={"FAST"})
                        nf.update()
        act.name = f"{target_name}|{act.name.split('|', 1)[1]}"


def load(src, name, free=False):
    """Import one AssetStudio export and fold its 0.01 scene root into the team root. Returns the
    objects it added and its armature."""
    before = set(bpy.data.objects)
    before_actions = set(bpy.data.actions)
    bpy.ops.import_scene.fbx(filepath=src, use_anim=True, automatic_bone_orientation=False, ignore_leaf_bones=False)
    added = [o for o in bpy.data.objects if o not in before]
    added_actions = set(bpy.data.actions) - before_actions
    old_roots = [o for o in added if o.parent is None and o.type == "EMPTY" and abs(o.scale.x - 0.01) < 1e-6]
    for arm in [o for o in added if o.parent is None and o.type == "ARMATURE" and abs(o.scale.x - 0.01) < 1e-6]:
        arm.scale = (1.0, 1.0, 1.0)
        arm.parent = root
        arm.name = name
    for old in old_roots:
        for child in list(old.children):
            # The child keeps the root's axis conversion and gains metres: the 0.01 root only
            # converted AssetStudio's centimetres.
            world = child.matrix_world.copy()
            child.parent = root
            child.matrix_world = world
            child.scale = child.scale * 100.0
            child.location = child.location * 100.0
    kept = [o for o in added if o not in old_roots]
    for old in old_roots:
        bpy.data.objects.remove(old)
    arm = next(o for o in kept if o.type == "ARMATURE")
    if spec.get("promote_root") and arm.parent not in (None, root) and arm.name.split(".")[0] == "root" \
            and "root" not in arm.data.bones:
        holder = arm.parent
        _promote_root(arm, holder, name, added_actions)
        kept = [o for o in kept if o != holder]
    # The importer connects a bone whose head sits on its parent's tail, and a connected bone
    # ignores its location keys. GFL2 prop takes move a prop's bones by location, so a prop's
    # bones are freed (<free>). Its rest stays where it was. A crew rig stays connected: donor
    # clips key its arms at the donor's bone lengths, which the connection ignores.
    if free and any(b.use_connect for b in arm.data.bones):
        bpy.context.view_layer.objects.active = arm
        bpy.ops.object.mode_set(mode="EDIT")
        for eb in arm.data.edit_bones:
            eb.use_connect = False
        bpy.ops.object.mode_set(mode="OBJECT")
    return kept, arm


def stem_of(src):
    return src.replace("\\", "/").rsplit("/", 1)[-1].rsplit(".", 1)[0]


for src in spec["members"]:
    load(src, f"{team}_{stem_of(src)}")
for src in spec["props"]:
    load(src, f"{team}_{stem_of(src)}", free=True)
for o in list(bpy.data.objects):
    if o.type == "MESH" and (o.name.endswith("_lod1") or (spec.get("promote_root") and "_lod1." in o.name)):
        bpy.data.objects.remove(o)


def split_part(cut):
    """Give part of a prop its own bone: the loose pieces weighted to "from" that lie wholly
    below "below" or above "above", or whose centres lie below "mid_below" or above
    "mid_above" (metres along the prop's own "axis" at rest, Y by default), move onto a new
    bone "bone", a child of "from". Its head is the pieces' centre, or with "head": "top" the
    middle of their top three centimetres along Y (a bipod leg's hinge). GFL2 builds Fabric's
    mortar from loose pieces, each on one bone, but its barrel and baseplate share one, and so
    do the bipod's legs, and the carry parts them. A child of "from" at rest plays every GFL2
    take as the shared bone did, so only a state that places it moves it. "y_below" also leaves
    out any piece reaching that high on Y (the traverse handwheels, out at the bipod's sides
    above its legs, which must not fold away with a leg)."""
    arm = bpy.data.objects[cut["prop"]]
    picked = {}
    for mesh in (o for o in arm.children_recursive if o.type == "MESH"):
        source = mesh.vertex_groups.get(cut["from"])
        if source is None:
            continue
        rel = arm.matrix_world.inverted() @ mesh.matrix_world
        owner = {v.index: max(v.groups, key=lambda g: g.weight).group for v in mesh.data.vertices if v.groups}
        chosen = []
        for piece in pieces_of(mesh):
            if all(owner.get(i) == source.index for i in piece) \
                    and cut_takes(cut, [rel @ mesh.data.vertices[i].co for i in piece]):
                chosen += piece
        picked[mesh] = (rel, chosen)
    pts = [rel @ m.data.vertices[i].co for m, (rel, ids) in picked.items() for i in ids]
    centre = sum(pts, Vector()) / len(pts)
    if cut.get("head") == "top":
        top = max(p.y for p in pts)
        crown = [p for p in pts if p.y > top - 0.03]
        centre = sum(crown, Vector()) / len(crown)
    # A bone the prop already has takes the pieces as they are (the barrel's collar, which
    # clamps it to the bipod's traverse bar, given to the bipod so its handwheel stays joined
    # when the barrel goes to another carrier).
    if cut["bone"] not in arm.data.bones:
        bpy.context.view_layer.objects.active = arm
        bpy.ops.object.mode_set(mode="EDIT")
        eb = arm.data.edit_bones.new(cut["bone"])
        eb.head, eb.tail = centre, centre + Vector((0.0, 0.1, 0.0))
        eb.parent = arm.data.edit_bones[cut["from"]]
        bpy.ops.object.mode_set(mode="OBJECT")
    for mesh, (rel, ids) in picked.items():
        group = mesh.vertex_groups.get(cut["bone"]) or mesh.vertex_groups.new(name=cut["bone"])
        mesh.vertex_groups[cut["from"]].remove(ids)
        group.add(ids, 1.0, "REPLACE")
    print(f"split {cut['prop']}: {len(pts)} vertices from {cut['from']} onto {cut['bone']} at {tuple(round(v, 3) for v in centre)}")


for cut in spec.get("split", []):
    split_part(cut)

# Takes from other GFL2 scenes (the ult). The crew's rest comes from the skin's bind pose, the
# same in every scene, so a crew member's take from there plays on the team's own armature. A
# prop's rest is wherever that scene had it, so a prop's take is read off the scene's own
# objects instead (see track), which stay loaded as references until the tracks are read.
extras, extra_objects = {}, []
for src in spec.get("extra_sources", []):
    before_actions = set(bpy.data.actions)
    added, arm = load(src, f"ref_{stem_of(src)}", free=True)
    for a in set(bpy.data.actions) - before_actions:
        a.use_fake_user = True
    extras[stem_of(src)] = arm
    extra_objects += added

arms = {o.name: o for o in bpy.data.objects if o.type == "ARMATURE" and o not in extra_objects}
members = {name: arms[name] for name in spec["crew"]}
props = {name: arms[name] for name in spec["prop_names"]}
# Each prop armature's own placement from the import: it carries the FBX axis conversion as a
# rotation on the object, which a prop playing its native take needs back.
prop_base = {name: (obj.matrix_parent_inverse.copy(), obj.matrix_basis.copy()) for name, obj in props.items()}
# Actions per armature, by clip name: AssetStudio names a take "<armature>|<clip>|Base Layer",
# and Blender suffixes the armature part when several imports share a name.
clips = {}
for a in bpy.data.actions:
    parts = a.name.split("|")
    if len(parts) >= 2:
        clips.setdefault(parts[1], []).append(a)


def action_for(arm, clip):
    """The import of <clip> made for this armature: the one whose bones it animates."""
    donor = spec.get("donor_prefix")
    if donor:
        for a in clips.get(clip, []):
            if any('pose.bones["' in c.data_path for c in fcurves(a)) and a.name.startswith(donor):
                return a
    for a in clips.get(clip, []):
        if any('pose.bones["' in c.data_path for c in fcurves(a)) and a.name.startswith(arm.name.split(".")[0]):
            return a
    # Props share the scene root's name, so fall back to the clip's only import that animates
    # bones. A prop's leaf empties (the rifle's bolt and magazine) carry copies of their own.
    found = [a for a in clips.get(clip, []) if any('pose.bones["' in c.data_path for c in fcurves(a))]
    return found[0] if len(found) == 1 else None


def find(name, under):
    """An object named <name> below <under> (its weapon socket or holder)."""
    stack = list(under.children)
    while stack:
        o = stack.pop()
        if o.name.split(".")[0] == name:
            return o
        stack.extend(o.children)
    return None


def formation(arm):
    """A member's place in the team: her root bone's location and rotation at the first frame of
    her native idle. The donor clips start their root at rest, so they lose it."""
    idle = action_for(arm, spec["formation_clip"][arm.name])
    loc, rot = [0.0, 0.0, 0.0], [1.0, 0.0, 0.0, 0.0]
    for fc in fcurves(idle):
        if fc.data_path == 'pose.bones["root"].location':
            loc[fc.array_index] = fc.keyframe_points[0].co.y
        elif fc.data_path == 'pose.bones["root"].rotation_quaternion':
            rot[fc.array_index] = fc.keyframe_points[0].co.y
    return Vector(loc), rot


# Leaf empties carry their own copies of every take. They deform nothing, so they stay still.
for o in bpy.data.objects:
    if o.type == "EMPTY" and o.animation_data:
        o.animation_data_clear()

# Markers on a prop's bone (the launcher's muzzle), "at" in the prop armature's own space at rest.
# They ride every take on the same path, so the Unity bake can hang a skill point on one.
for mark in spec.get("markers", []):
    host = props[mark["prop"]]
    empty = bpy.data.objects.new(mark["name"], None)
    scene.collection.objects.link(empty)
    empty.parent, empty.parent_type, empty.parent_bone = host, "BONE", mark["bone"]
    # A bone child hangs from the bone's tail. Placed from the bone's rest frame, so whatever pose
    # the import left the bone in does not move the marker off the prop.
    bone = host.data.bones[mark["bone"]]
    empty.matrix_parent_inverse = Matrix.Identity(4)
    empty.matrix_basis = (bone.matrix_local @ Matrix.Translation((0.0, bone.length, 0.0))).inverted() @ Matrix.Translation(Vector(mark["at"]))


def reset(obj):
    ad = obj.animation_data_create()
    ad.action = None
    for track in list(ad.nla_tracks):
        ad.nla_tracks.remove(track)
    for c in list(obj.constraints):
        obj.constraints.remove(c)
    # Taking an action away leaves the bones in its last pose, so they go back to rest.
    if obj.type == "ARMATURE":
        for pb in obj.pose.bones:
            pb.matrix_basis = Matrix.Identity(4)
    return ad


def assign(ad, action):
    """Give an object an action. Blender ties an action's slot to the object it was imported
    with, so an action from another import plays on a differently named object only once a
    slot is chosen for it."""
    ad.action = action
    if action is None or not len(action.slots):
        return
    own = {s.identifier for s in action.slots}
    if ad.action_slot is None or ad.action_slot.identifier not in own:
        ad.action_slot = action.slots[0]


def play(obj, action, start, loop):
    ad = reset(obj)
    track = ad.nla_tracks.new()
    strip = track.strips.new(action.name, int(start), action)
    if strip.action_slot is None and len(action.slots):
        strip.action_slot = action.slots[0]
    strip.extrapolation = "HOLD"
    if loop:
        strip.repeat = 4.0
    return strip


def play_pingpong(obj, action, first, last):
    """Play frames <first> to <last> of an action forwards from frame 1 and then backwards."""
    strip = play(obj, action, 1, False)
    strip.action_frame_start, strip.action_frame_end = first, last
    strip.frame_end = 1 + (last - first)
    back = strip.id_data.animation_data.nla_tracks[0].strips.new(f"{action.name} back", int(strip.frame_end), action)
    if back.action_slot is None and len(action.slots):
        back.action_slot = action.slots[0]
    back.action_frame_start, back.action_frame_end = first, last
    back.frame_end = back.frame_start + (last - first)
    back.use_reverse = True
    back.extrapolation = "HOLD_FORWARD"


def bake(objs, end, types):
    """Bake the objects' NLA and constraints into a fresh action each. The crew bake their poses
    only: their object transforms carry the fold's scale and placement and never move, and an
    object bake re-derives them wrongly through the 0.01 scene root."""
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.nla.bake(frame_start=1, frame_end=end, only_selected=False, visual_keying=True,
                     clear_constraints=True, use_current_action=False, bake_types=types)
    for o in objs:
        for track in list(o.animation_data.nla_tracks):
            o.animation_data.nla_tracks.remove(track)


def key_location(obj, data_path, frame, value):
    if data_path:
        pb = obj.pose.bones[data_path]
        pb.location = value
        pb.keyframe_insert("location", frame=frame)
    else:
        obj.location = value
        obj.keyframe_insert("location", frame=frame)


def ground(v):
    return Vector((v.x, v.y, 0.0))


def preview(name, length):
    """Side and front views at four points of the state, one PNG per view per point, for checking."""
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.color_type = "OBJECT"
    scene.render.resolution_x, scene.render.resolution_y = 420, 360
    cam = bpy.data.objects.get("preview_cam") or bpy.data.objects.new("preview_cam", bpy.data.cameras.new("preview_cam"))
    if cam.name not in scene.collection.objects:
        scene.collection.objects.link(cam)
    scene.camera = cam
    for i, o in enumerate(o for o in scene.objects if o.type == "MESH"):
        o.color = (0.35 + (i * 0.37) % 0.6, 0.35 + (i * 0.61) % 0.6, 0.35 + (i * 0.83) % 0.6, 1)
    for k, f in enumerate(sorted({1, max(1, length // 3), max(1, 2 * length // 3), length})):
        scene.frame_set(f)
        meshes = [o for o in scene.objects if o.type == "MESH"]
        pts = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        print(f"preview {name} f{f}: bounds {tuple(round(v, 2) for v in lo)} {tuple(round(v, 2) for v in hi)}")
        if k == 0:
            for o in meshes:
                b = [o.matrix_world @ Vector(c) for c in o.bound_box]
                size = Vector((max(p.x for p in b) - min(p.x for p in b), max(p.y for p in b) - min(p.y for p in b), max(p.z for p in b) - min(p.z for p in b)))
                print(f"   mesh {o.name:36} centre {tuple(round(v, 2) for v in sum(b, Vector()) / 8)} size {tuple(round(v, 2) for v in size)}")
        for view, offset in (("side", Vector((-4.5, 0, 0.9))), ("front", Vector((0, -4.5, 0.9)))):
            cam.location = Vector((0, 0, 0.8)) + offset
            cam.rotation_euler = (Vector((0, 0, 0.8)) - cam.location).to_track_quat("-Z", "Y").to_euler()
            scene.render.filepath = (f"{out_dir}/first/{name.lower()}_{view}.png" if first_only
                                     else f"{out_dir}/preview/{name.lower()}_{view}_{k}_f{f}.png")
            bpy.ops.render.render(write_still=True)


def ref_grips(g, sides):
    """The grips a "grips_ref" (<g>) reads off a reference scene for each of <sides>, kept in the
    prop's own space: each wrist's whole placement there, so the hand turns as it does there, and
    its elbow. The elbow comes along as the arm's bend: the wrist's turn is the reference's, so
    the forearm has to come in from where the reference has it or the wrist bends back. "shift"
    moves a hand along the prop (in its own space) from where the reference has it, for a hand the
    carrier cannot reach there (a front grip, with her chest square on), and "elbow_push" moves an
    elbow's bend target in the team's frame (x her left, z up), to swing that arm's elbow out from
    her body where it would cut through it. "close" and "hinge" are as a carry's grips take them."""
    out = {}
    for side in sides:
        move = Matrix.Translation(Vector(g.get("shift", {}).get(side, (0.0, 0.0, 0.0))))
        out[side] = {"whole": move @ tracks[("grip", g["prop_ref"], g["carrier_ref"], side, g["frame"])],
                     "elbow": move @ tracks[("grip_elbow", g["prop_ref"], g["carrier_ref"], side, g["frame"])]}
        if side in g.get("elbow_push", {}):
            out[side]["push"] = Vector(g["elbow_push"][side])
        if "close" in g:
            out[side]["close"] = g["close"]
        if g.get("hinge"):
            out[side]["hinge"] = True
    return out


def sling(obj, prop, how):
    """Carry a prop on a crew member's bone (her spine, by default), the way a launcher is slung.

    The prop is placed by its mesh at frame 1, in the carrier's own frame (x right, y back, z up
    from her root, the team facing -Y): its centre goes to "at" (metres), and its long axis
    points along "dir". A Child Of constraint on the bone then holds that relation, so the prop
    rides her body."""
    arm = members[how["carrier"]]
    bone = how.get("bone", spine_bone)
    scene.frame_set(1)
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj.location, obj.rotation_mode, obj.rotation_euler = (0, 0, 0), "XYZ", (0, 0, 0)
    obj.scale = (1, 1, 1)

    # The prop's mesh in its armature's space: its centre and its longest axis.
    pts = []
    for mesh in (o for o in obj.children_recursive if o.type == "MESH"):
        rel = obj.matrix_world.inverted() @ mesh.matrix_world
        pts += [rel @ Vector(c) for c in mesh.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    centre, extent = (lo + hi) / 2, hi - lo
    axis = Vector([1.0 if i == max(range(3), key=lambda k: extent[k]) else 0.0 for i in range(3)])
    # "pivot" names the point of the prop that goes to "at" (the laptop's hinge), in its own space.
    if "pivot" in how:
        centre = Vector(how["pivot"])

    # "at" is measured from her root, or from the head of "from_bone" (a shoulder for a prop
    # resting on it), at frame 1.
    origin = (arm.matrix_world @ arm.pose.bones[how.get("from_bone", "root")].matrix).translation
    at = Vector(how.get("at", (0.0, 0.2, 1.0)))
    if "rot" in how:
        # A full turn (degrees, XYZ) from the prop's own axes, for a prop whose long axis alone
        # does not fix how it is held (the laptop lying flat).
        turn = Euler([math.radians(v) for v in how["rot"]], "XYZ").to_matrix().to_4x4()
    else:
        direction = Vector(how.get("dir", (0.3, 0.0, 1.0))).normalized()
        if how.get("flip"):
            direction = -direction
        turn = axis.rotation_difference(direction).to_matrix().to_4x4()
    if how.get("facing"):
        # "at" and the turn are taken in her own facing at frame 1 rather than the team's, for a
        # member whose take turns her: the way the bone it rides points (the spine bones point
        # forward at rest), level. Her hips can face elsewhere while she points.
        ride = arm.pose.bones[bone]
        ahead = arm.matrix_world.to_3x3() @ (ride.tail - ride.head)
        ahead.z = 0.0
        face = Vector((0.0, -1.0, 0.0)).rotation_difference(ahead.normalized()).to_matrix().to_4x4()
        at = face.to_3x3() @ at
        turn = face @ turn
    spot = origin + at
    desired = Matrix.Translation(spot - (turn @ centre)) @ turn
    # "tilt" (degrees, XYZ, the carrier's frame) turns the placed prop about its contact point
    # "at", with the grips (the barrel leaned out off the gunner's shoulder, her hands going
    # with it), so a lean can be tried without working the grips out again.
    tilt = Euler([math.radians(v) for v in how.get("tilt", (0.0, 0.0, 0.0))], "XYZ").to_matrix()
    desired = Matrix.Translation(spot) @ tilt.to_4x4() @ Matrix.Translation(-spot) @ desired
    if "ride" in how:
        # Tilt and grips in the carrier's frame are worked out from "at", which a ride replaces.
        if "tilt" in how or (how.get("grips") and how.get("grip_space") != "prop"):
            raise SystemExit(f"{how['carrier']}: a ride takes no tilt, and its grips are in the prop's space")
        # "ride" places the prop on the ride bone itself ("at" metres and "rot" degrees XYZ in
        # the bone's frame at frame 1), so a carry worked out in one state sits the same on her
        # body in another whose pose differs (the barrel from the run, on her chest as she stands).
        r = how["ride"]
        on = no_scale(arm.matrix_world @ arm.pose.bones[bone].matrix)
        desired = on @ Matrix.Translation(Vector(r["at"])) @ Euler([math.radians(v) for v in r["rot"]], "XYZ").to_matrix().to_4x4()

    if "steady" in how:
        steady(obj, how, arm, bone, desired, centre)
    else:
        rigid(obj, arm, bone, desired)
    # Bones of the prop posed as its native idle has them at frame 1 (the laptop's lid, closed).
    for bname, basis in how.get("_idle_pose", {}).items():
        pb = obj.pose.bones[bname]
        pb.location, pb.rotation_quaternion, pb.scale = basis
    # Folded parts for the carry: a bone turned "angle" degrees about "axis" through "about" (the
    # prop's own space at rest), with the bones in "keep" held where they were, so a part can
    # fold although its child must not move (the mortar's bipod, whose child is the tube).
    for fold in how.get("fold", []):
        bpy.context.view_layer.update()
        kept = {n: obj.pose.bones[n].matrix.copy() for n in fold.get("keep", [])}
        pb = obj.pose.bones[fold["bone"]]
        about = Vector(fold["about"])
        turn = Quaternion(Vector(fold.get("axis", (1.0, 0.0, 0.0))), math.radians(fold["angle"])).to_matrix().to_4x4()
        pb.matrix = Matrix.Translation(about) @ turn @ Matrix.Translation(-about) @ pb.matrix
        bpy.context.view_layer.update()
        for n, m in kept.items():
            obj.pose.bones[n].matrix = m
            bpy.context.view_layer.update()
        for n in [fold["bone"]] + list(kept):
            key_pose(obj.pose.bones[n], 1)
    # Grip points, kept in the prop's own space so they ride it: hand placements read from a
    # reference scene ("grips_ref", the wrist's whole placement, so the hand turns as it does
    # there), or points given in the carrier's frame from "at".
    if "grips_ref" in how:
        g = how["grips_ref"]
        return ref_grips(g, g.get("sides", ("L", "R")))
    grips = {}
    back = desired.to_3x3().inverted()
    for side, g in how.get("grips", {}).items():
        if isinstance(g, dict) and how.get("grip_space") == "prop":
            # Grips already in the prop's own space (read off another state's carry).
            grips[side] = {k: (Vector(v) if isinstance(v, list) else v) for k, v in g.items()}
        elif isinstance(g, dict):
            # A grip with a hand direction: where the knuckles point ("fingers") and which way
            # across the palm the thumb lies ("thumb") or which way the palm faces ("palm"), in the carrier's frame.
            fingers = g["fingers"]
            grips[side] = {"at": desired.inverted() @ (spot + tilt @ Vector(g["at"])),
                           "fingers": fingers if isinstance(fingers, str) else back @ (tilt @ Vector(fingers))}
            for k in ("thumb", "palm"):
                if k in g:
                    grips[side][k] = back @ (tilt @ Vector(g[k]))
            for k in ("hinge", "twist_limit"):
                if k in g:
                    grips[side][k] = g[k]
            if "pole" in g:
                # Where the elbow bends towards, from "at"'s origin in the carrier's frame (the
                # gunner's elbow under the barrel, her forearm wrapped round it).
                grips[side]["pole"] = desired.inverted() @ (spot + tilt @ Vector(g["pole"]))
        else:
            grips[side] = desired.inverted() @ (spot + tilt @ Vector(g))
    return grips


def on_ground(obj, how):
    """Stand a prop on the ground beside a crew member, facing her: "distance" metres from her
    root, "angle" degrees round from the way her spine points at frame 1 (positive to her left),
    its own +Z turned towards her and its +Y up. "lid" opens "lid_bone" that many degrees past
    its rest about the hinge."""
    g = how["ground"]
    arm = members[how["carrier"]]
    scene.frame_set(1)
    reset(obj)
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj.rotation_mode = "XYZ"
    # Placed once, where the first state that sets it down has her at its first frame, and kept
    # there in every later state: a prop on the ground does not move between states.
    key = (how["carrier"], json.dumps(g, sort_keys=True))
    if key in grounded:
        obj.matrix_basis = grounded[key][0].copy()
        if grounded[key][1] is not None:
            obj.pose.bones[g["lid_bone"]].matrix_basis = grounded[key][1].copy()
        bpy.context.view_layer.update()
        return
    spine = arm.pose.bones[spine_bone]
    ahead = arm.matrix_world.to_3x3() @ (spine.tail - spine.head)
    ahead.z = 0.0
    ahead.normalize()
    out = Matrix.Rotation(math.radians(g.get("angle", 0.0)), 3, "Z") @ ahead
    base = (arm.matrix_world @ arm.pose.bones["root"].matrix).translation
    spot = Vector((base.x, base.y, 0.0)) + out * g.get("distance", 0.5)
    up, toward = Vector((0, 0, 1)), -out
    turn = Matrix((up.cross(toward), up, toward)).transposed().to_4x4()
    pivot = Vector(g.get("pivot", (0.0, 0.0, 0.0)))
    obj.matrix_basis = Matrix.Translation(spot) @ turn @ Matrix.Translation(-pivot)
    if "lid" in g:
        # The hinge runs along the prop's X through the lid bone's head.
        lid = obj.pose.bones[g["lid_bone"]]
        hinge = lid.head.copy()
        lid.matrix = Matrix.Translation(hinge) @ Matrix.Rotation(math.radians(-g["lid"]), 4, "X") @ Matrix.Translation(-hinge) @ lid.matrix
    bpy.context.view_layer.update()
    grounded[key] = (obj.matrix_basis.copy(), obj.pose.bones[g["lid_bone"]].matrix_basis.copy() if "lid" in g else None)


def steady(obj, how, arm, bone, desired, pivot):
    """Key a carried prop frame by frame: its pivot stays at "at" from "from_bone", and it takes
    only a share ("steady") of the bone's turn since frame 1. A donor run sways the chest from
    side to side, which a launcher resting on the shoulder should not copy in full."""
    share = float(how["steady"])
    lead = how.get("from_bone", "root")
    at = Vector(how.get("at", (0.0, 0.2, 1.0)))
    first = no_scale(arm.matrix_world @ arm.pose.bones[bone].matrix)
    rest_rot = desired.to_quaternion()
    obj.rotation_mode = "XYZ"
    prev = None
    for f in range(1, scene.frame_end + 1):
        scene.frame_set(f)
        now = no_scale(arm.matrix_world @ arm.pose.bones[bone].matrix)
        turned = (now @ first.inverted()).to_quaternion() @ rest_rot
        rot = rest_rot.slerp(turned, share)
        spot = (arm.matrix_world @ arm.pose.bones[lead].matrix).translation + at
        placed = Matrix.Translation(spot) @ rot.to_matrix().to_4x4() @ Matrix.Translation(-pivot)
        loc, q, _ = placed.decompose()
        prev = q.to_euler("XYZ", prev) if prev is not None else q.to_euler("XYZ")
        obj.location, obj.rotation_euler = loc, prev
        obj.keyframe_insert("location", frame=f)
        obj.keyframe_insert("rotation_euler", frame=f)


def rigid(obj, arm, bone, desired):
    """Hold a carried prop on the bone with a Child Of constraint, as placed at frame 1."""
    c = obj.constraints.new("CHILD_OF")
    c.target, c.subtarget = arm, bone
    c.use_scale_x = c.use_scale_y = c.use_scale_z = False
    target = arm.matrix_world @ arm.pose.bones[bone].matrix
    loc, rot, _ = target.decompose()
    target = Matrix.Translation(loc) @ rot.to_matrix().to_4x4()
    # world(armature) = target @ inverse.
    c.inverse_matrix = target.inverted() @ desired


def clip_span(action, part):
    """The frames of an action a part plays: its "range", or the whole action."""
    if "range" in part:
        return float(part["range"][0]), float(part["range"][1])
    return float(action.frame_range[0]), float(action.frame_range[1])


def pose_at(arm, action, frame):
    """Every pose bone's basis on an armature when it plays <action> at <frame>."""
    ad = reset(arm)
    assign(ad, action)
    scene.frame_set(int(frame))
    basis = {pb.name: (pb.location.copy(), pb.rotation_quaternion.copy(), pb.scale.copy()) for pb in arm.pose.bones}
    ad.action = None
    return basis


def subtree(arm, top):
    names, stack = set(), [arm.data.bones[top]]
    while stack:
        b = stack.pop()
        names.add(b.name)
        stack.extend(b.children)
    return names


def hold_bones(arm, basis, names):
    """Set the named bones of a baked action to one pose for its whole length."""
    for fc in fcurves(arm.animation_data.action):
        if not fc.data_path.startswith('pose.bones["'):
            continue
        bone = fc.data_path.split('"')[1]
        if bone not in names:
            continue
        loc, rot, scl = basis[bone]
        source = {"location": loc, "rotation_quaternion": rot, "scale": scl}.get(fc.data_path.rsplit(".", 1)[-1])
        if source is None:
            continue
        value = source[fc.array_index]
        for kp in fc.keyframe_points:
            kp.co.y = kp.handle_left.y = kp.handle_right.y = value
        fc.update()


def no_scale(m):
    loc, rot, _ = m.decompose()
    return Matrix.Translation(loc) @ rot.to_matrix().to_4x4()


def match(obj, prop, how):
    """Hold a prop on a carrier's bone exactly as the reference scene holds it at one frame (the
    launcher on the gunner's shoulder in the ult): a Child Of constraint on the bone keeps the
    relation read_tracks found there."""
    arm = members[how["carrier"]]
    bone = how.get("bone", "Wrist_R")
    m = how["match"]
    reset(obj)
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj.location, obj.rotation_mode, obj.rotation_euler, obj.scale = (0, 0, 0), "XYZ", (0, 0, 0), (1, 1, 1)
    c = obj.constraints.new("CHILD_OF")
    c.target, c.subtarget = arm, bone
    c.use_scale_x = c.use_scale_y = c.use_scale_z = False
    inv = tracks[("match", m["prop_ref"], m["carrier_ref"], bone, m["frame"])]
    if "offset" in m:
        inv = inv @ Matrix.Translation(Vector(m["offset"]))
    c.inverse_matrix = inv


def follow(obj, how, offset, length):
    """Key a prop frame by frame where the reference scene has it (the launcher through the
    ult), moved with its carrier from her spot in that scene to her spot in the team (<offset>,
    a placement). "bones" names the prop's own bones that play the reference take too (the
    mortar's shell down the tube), and every other bone holds the prop's native idle at frame 1
    (the spare shells where the idle lays them)."""
    idle_basis = None
    if how.get("bones"):
        idle_basis = pose_at(obj, action_for(obj, spec["prop_idle"][obj.name]), 1)
    reset(obj)
    obj.matrix_parent_inverse = Matrix.Identity(4)
    # Euler keys, as every other prop placement bakes to: the review plays all the states on
    # one object, which reads only the rotation channels of its own rotation mode.
    obj.rotation_mode = "XYZ"
    placements = tracks[("follow", how["prop_ref"], tuple(how["range"]))]
    prev = None
    n = len(placements)
    for f in range(1, length + 1):
        i = f - 1
        if length == 2 * n - 1 and i >= n:
            # A ping-pong state plays the track back down as its crew play their clips backwards.
            i = 2 * (n - 1) - i
        placed = offset @ placements[min(i, n - 1)]
        loc, rot, _ = placed.decompose()
        prev = rot.to_euler("XYZ", prev) if prev is not None else rot.to_euler("XYZ")
        obj.location, obj.rotation_euler, obj.scale = loc, prev, (1, 1, 1)
        obj.keyframe_insert("location", frame=f)
        obj.keyframe_insert("rotation_euler", frame=f)
        obj.keyframe_insert("scale", frame=f)
        if idle_basis is not None:
            own = tracks[("follow_bones", how["prop_ref"], tuple(how["range"]))][min(i, n - 1)]
            for pb in obj.pose.bones:
                if pb.name in own:
                    pb.matrix_basis = own[pb.name]
                elif f == 1 and pb.name != "Prop":
                    pb.location, pb.rotation_quaternion, pb.scale = idle_basis[pb.name]
                else:
                    continue
                key_pose(pb, f)
                pb.keyframe_insert("scale", frame=f)


def carry_bones(obj, how, length):
    """Key single bones of a prop onto a crew member's bone frame by frame, held as the team's
    idle holds them ("bone_match": the mortar's loaded shell in the loader's hands while the
    mortar rides the gunner's back), then shrink the bones named in "hide" to nothing from the
    state frame given (the spare shells while the mortar is carried, the shell once it leaves
    the tube). "bone_sling" carries a single bone of a prop on a crew member's bone as `sling`
    carries a whole prop ("at" from "from_bone" in the team's frame at frame 1, "rot" from the
    prop's own axes, "pivot" in its own space): the mortar's baseplate on the loader's back
    while the barrel rides the gunner's. "spins" turns a bone about one of its own axes at a
    steady rate from its pose for the whole take (a drone's rotors). Runs after the prop is
    placed, so the prop's own placement is undone."""
    for bname, s in how.get("bone_sling", {}).items():
        arm = members.get(s.get("carrier"))
        pb = obj.pose.bones[bname]
        rest = obj.data.bones[bname].matrix_local
        if "turn" in s:
            # A constant turn about the bone's own head, in its rest axes (a bipod leg folded
            # against the other about its hinge), riding wherever its parent is carried.
            # "shift" (metres in the prop's rest frame) also moves it (the bipod's traverse head,
            # off its top beside the loader's head and down alongside the folded legs).
            q = Euler([math.radians(v) for v in s["turn"]], "XYZ").to_quaternion()
            loc = rest.to_3x3().inverted() @ Vector(s.get("shift", (0.0, 0.0, 0.0)))
            for f in range(1, length + 1):
                pb.location, pb.rotation_quaternion = loc, q
                key_pose(pb, f)
            continue
        if s.get("stay"):
            # Held at its rest on the prop while a parent bone is carried elsewhere (the barrel in
            # the gunner's hands, where the prop is placed, while its parent the bipod rides the
            # loader's back).
            for f in range(1, length + 1):
                scene.frame_set(f)
                pb.matrix = rest
                bpy.context.view_layer.update()
                key_pose(pb, f)
            continue
        scene.frame_set(1)
        ride = s.get("bone", spine_bone)
        if "as" in s:
            # Held as another bone is held in the team's idle ("as": the loaded shell in the
            # loader's hands): the part's axis "from_axis" through "from" (its own space at rest)
            # goes along the held bone's "to_axis" through "to", so the barrel's foot sits in the
            # hand under the shell's tail. The carrier rides her own "bone" in that relation.
            a = s["as"]
            rel = tracks[("bone_match", obj.name, a["bone"], a["holder"], a.get("wrist", "Wrist_R"), a.get("frame", 1))]
            onto = Vector(a["from_axis"]).normalized().rotation_difference(Vector(a["to_axis"]).normalized())
            line = Matrix.Translation(Vector(a["to"])) @ onto.to_matrix().to_4x4() @ Matrix.Translation(-Vector(a["from"]))
            held = rel @ obj.data.bones[a["bone"]].matrix_local.inverted() @ line
        elif s.get("local"):
            # "at" and "rot" in the ride bone's own frame, read off the carrier's rig (the gunner's
            # backpack, rigid on Chest_M, whose outer face the baseplate lies flat against), so the
            # part keeps its place on her whatever pose a state starts in.
            turn = Euler([math.radians(v) for v in s.get("rot", (0.0, 0.0, 0.0))], "XYZ").to_matrix().to_4x4()
            pivot = Vector(s.get("pivot", (0.0, 0.0, 0.0)))
            held = Matrix.Translation(Vector(s["at"]) - turn.to_3x3() @ pivot) @ turn
        else:
            origin = (arm.matrix_world @ arm.pose.bones[s.get("from_bone", "root")].matrix).translation
            turn = Euler([math.radians(v) for v in s.get("rot", (0.0, 0.0, 0.0))], "XYZ").to_matrix().to_4x4()
            if "along" in s:
                # "rot" stands the part upright, and the line from the first named bone's head
                # to the second's then tilts it with the carrier's back at frame 1 (the bipod
                # flat along the loader's spine however far her run leans her).
                low, high = (arm.matrix_world @ arm.pose.bones[n].head for n in s["along"])
                spine = (high - low).normalized()
                tilt = Vector((0.0, 0.0, 1.0)).rotation_difference(spine)
                turn = tilt.to_matrix().to_4x4() @ turn
            if "at_spine" in s:
                # "at" measured across, out from and up along her back (the gunner's backpack face,
                # which keeps its place on her back however far each state leans her).
                across = Vector((1.0, 0.0, 0.0))
                out = spine.cross(across).normalized()
                if out.y < 0:
                    out = -out
                a = s["at_spine"]
                offset = across * a[0] + out * a[1] + spine * a[2]
            else:
                offset = Vector(s["at"])
            pivot = Vector(s.get("pivot", (0.0, 0.0, 0.0)))
            desired = Matrix.Translation(origin + offset - turn @ pivot) @ turn
            held = no_scale(arm.matrix_world @ arm.pose.bones[ride].matrix).inverted() @ desired
        for f in range(1, length + 1):
            scene.frame_set(f)
            now = no_scale(arm.matrix_world @ arm.pose.bones[ride].matrix) @ held
            pb.matrix = obj.matrix_world.inverted() @ now @ rest
            bpy.context.view_layer.update()
            key_pose(pb, f)
        if s.get("grips"):
            # The carrier's hands on the part itself (the drum carried in front in both hands
            # while the rest of the prop is elsewhere), in the prop's space at rest, so they ride
            # the part's own placement.
            grips = {side: {k: (Vector(v) if isinstance(v, list) else v) for k, v in g.items()}
                     for side, g in s["grips"].items()}
            miss = hold(arm, obj, grips, length, on_bone=bname)
            print(f"{s['carrier']} holds {obj.name} {bname}, worst miss " + ", ".join(f"{k} {v:.3f}" for k, v in sorted(miss.items())))
    for bname, m in how.get("bone_match", {}).items():
        arm = members[m["carrier"]]
        rel = tracks[("bone_match", obj.name, bname, m["carrier"], m["bone"], m["frame"])]
        pb = obj.pose.bones[bname]
        for f in range(1, length + 1):
            scene.frame_set(f)
            wrist = no_scale(arm.matrix_world @ arm.pose.bones[m["bone"]].matrix)
            pb.matrix = obj.matrix_world.inverted() @ wrist @ rel
            bpy.context.view_layer.update()
            key_pose(pb, f)
    for bname, start in how.get("hide", {}).items():
        pb = obj.pose.bones[bname]
        for f in range(max(1, int(start) - 1), length + 1):
            scene.frame_set(f)
            # A bone at no scale makes its matrix singular for the visual bake, so a thousandth.
            pb.scale = (1.0, 1.0, 1.0) if f < int(start) else (0.001, 0.001, 0.001)
            pb.keyframe_insert("scale", frame=f)
    for bname, sp in how.get("spins", {}).items():
        pb = obj.pose.bones[bname]
        axis_ch = sp.get("axis", "Y")
        dps = float(sp.get("dps", 1080.0))
        base_q = pb.rotation_quaternion.copy()
        for f in range(1, length + 1):
            scene.frame_set(f)
            ang = math.radians(dps * (f - 1) / float(scene.render.fps))
            q = base_q @ Quaternion(Vector((1.0 if axis_ch == "X" else 0.0, 1.0 if axis_ch == "Y" else 0.0, 1.0 if axis_ch == "Z" else 0.0)), ang)
            if f > 1:
                q.make_compatible(pb.rotation_quaternion)
            pb.rotation_quaternion = q
            pb.keyframe_insert("rotation_quaternion", frame=f)


def animates(action, bone):
    return any(fc.data_path.startswith(f'pose.bones["{bone}"]') for fc in fcurves(action))


def key_pose(pb, frame):
    pb.keyframe_insert("location", frame=frame)
    pb.keyframe_insert("rotation_quaternion", frame=frame)


def turn_about(pb, q, pivot):
    """Turn a pose bone (armature space) by <q> about <pivot>, and its children with it."""
    pb.matrix = Matrix.Translation(pivot) @ q.to_matrix().to_4x4() @ Matrix.Translation(-pivot) @ pb.matrix
    bpy.context.view_layer.update()


# Opt-in per member ("anatomy": true): arms and legs move as the joints do, within the ranges a
# body has (degrees, from common clinical tables: AAOS-style ROM tables, wrist and forearm norms,
# scapulohumeral rhythm). Off, every anatomical path below is skipped. "easing" holds the ease
# that the member or prop being built asks for (see ease).
ANAT = {"on": False, "easing": None}
# The hinge each elbow and knee folds about, in its own bone's space (measured on the GFL2 doll
# rig between its standing, two-handed and kneeling poses), with its fold limit.
HINGE = {"Elbow": (Vector((0.0, 0.0, 1.0)), 145.0), "Knee": (Vector((0.0, 0.0, -1.0)), 140.0)}
# How much of a limb's roll along its length its twist bone carries rather than the joint above.
TWIST_SHARE = 0.6
WRIST = {"flex": 75.0, "ext": 70.0, "thumb": 22.0, "little": 32.0, "turn": 85.0}
ANKLE = {"up": 20.0, "down": 50.0, "roll": 35.0, "toes": 68.0}


def wrap_angle(v):
    """An angle (radians) brought within half a turn either way."""
    return (v + math.pi) % (2.0 * math.pi) - math.pi


def twist_angle(q, axis):
    """How far the turn <q> goes about the unit <axis> (its twist, the rest of it being swing),
    in radians, not yet wrapped."""
    return 2.0 * math.atan2(Vector((q.x, q.y, q.z)).dot(axis), q.w)


def rest_knuckles(arm, side):
    """A hand at rest (armature space): the way from the wrist to the middle knuckle, and the way
    across the knuckles towards the index finger, square to it."""
    bones = arm.data.bones
    w, mid, idx = (bones[f"{n}_{side}"].head_local for n in ("Wrist", "MiddleFinger1", "IndexFinger1"))
    fingers = (mid - w).normalized()
    across = (idx - mid) - fingers * fingers.dot(idx - mid)
    return fingers, across.normalized()


def body_axes(arm):
    """Her rest up, left and forward axes (armature space): chest over hips, hip to hip, and the
    way her feet point."""
    b = arm.data.bones
    up = (b["Chest_M"].head_local - b["Root_M"].head_local).normalized()
    left = b["Hip_L"].head_local - b["Hip_R"].head_local
    left = (left - up * left.dot(up)).normalized()
    fwd = up.cross(left)
    if fwd.dot(b["Toes_L"].head_local - b["Ankle_L"].head_local) < 0:
        fwd = -fwd
    return up, left, fwd


def from_rest(arm, name):
    """A pose bone's turn off its rest, armature space."""
    pb = arm.pose.bones[name]
    return (pb.matrix.to_3x3().normalized() @ arm.data.bones[name].matrix_local.to_3x3().inverted()).normalized()


def rhythm_turn(arm, side, aim):
    """The shoulder blade's turn for an arm pointing along <aim>: upward rotation of half the
    arm's raise above 30 degrees (the 2:1 scapulohumeral rhythm, up to 30 on top of the pose's
    own), and up to 12 degrees forward or back as the arm reaches ahead of or behind her. The axes
    come from the blade itself (its lever out to the shoulder joint) and her chest, so the turn
    lifts and carries the shoulder whichever side it is on."""
    sc, sh = arm.pose.bones[f"Scapula_{side}"], arm.pose.bones[f"Shoulder_{side}"]
    ch = from_rest(arm, "Chest_M")
    up = (ch @ body_axes(arm)[0]).normalized()
    ahead = ch @ Vector((0.0, 0.0, 1.0))   # the rig faces +Z at rest
    ahead = (ahead - up * ahead.dot(up)).normalized()
    lever = sh.head - sc.head
    lever -= up * lever.dot(up)
    if lever.length < 1e-6 or aim.length < 1e-6:
        return Quaternion()
    lever.normalize()
    aim = aim.normalized()
    upward = max(0.0, min(30.0, (math.degrees(aim.angle(-up)) - 30.0) / 2.0))
    forth = max(-12.0, min(12.0, 15.0 * aim.dot(ahead)))
    # Turning the lever about (lever x up) by a positive angle lifts it, and about (lever x ahead)
    # it carries it forward.
    lift_axis = lever.cross(up).normalized()
    forth_axis = lever.cross(ahead)
    q = Quaternion(lift_axis, math.radians(upward))
    if forth_axis.length > 1e-6:
        q = q @ Quaternion(forth_axis.normalized(), math.radians(forth))
    return q


def scapula_rhythm(arm, side, target):
    """Turn the shoulder blade by the rhythm's turn for the arm reaching <target>, against the
    rhythm's turn for where the hand is now, so the pose's own blade is kept where they agree."""
    sc = arm.pose.bones[f"Scapula_{side}"]
    sh = arm.pose.bones[f"Shoulder_{side}"].head
    now = arm.pose.bones[f"Wrist_{side}"].head
    if (target - sh).length < 1e-6 or (now - sh).length < 1e-6:
        return
    q = rhythm_turn(arm, side, target - sh) @ rhythm_turn(arm, side, now - sh).inverted()
    turn_about(sc, q, sc.head.copy())


def anat_reach(arm, side, target, pole, limb, hand=None, weight=1.0, memo=None, pole_lock=False, elbow_clear=0.0):
    """Two-bone reach that moves as the joints do. The upper bone points the middle joint where
    <pole> says and rolls along its length (shared with its twist bone) only by as much as the
    reach changes the plane the limb bends in, so a pose's own set of its joints is kept: a reach
    to where the hand already is moves nothing. The lower bone folds about the hinge the upper
    bone carries, within the joint's fold (never further past straight or bent than the pose
    already is). For an arm, if <pole> would turn the upper arm more than 60 degrees along its
    length the elbow goes round its circle as little as keeps it nearer that.

    <hand> (an armature-space turn the hand is to take, a grip's) lets the elbow go round its
    circle, by <weight>, to where that grip asks no more of the arm than it has: the forearm's
    turn, the wrist's bend, the humeral rotation and the shoulder's reach back each within range,
    as a person swings the elbow out to take a grip behind them. <memo> (kept from frame to frame)
    holds where the elbow went, so it keeps near there and cannot jump between two places that suit
    alike. With <pole_lock> the elbow stays on <pole>'s place on the circle (used after smoothing
    the elbow trajectory)."""
    top, mid, end = limb
    if top == "Shoulder":
        scapula_rhythm(arm, side, target)
    sh, el, wr = (arm.pose.bones[f"{n}_{side}"] for n in limb)
    twist = arm.pose.bones.get(f"{top}Part1_{side}")
    axis_local, fold_max = HINGE[mid]
    s, e, w = sh.head.copy(), el.head.copy(), wr.head.copy()
    a, b = (e - s).length, (w - e).length
    d = target - s
    if d.length < 1e-6:
        return
    full = a + b
    dist = min(max(d.length, abs(a - b) + 1e-4), full - 1e-4)
    if top == "Shoulder" and hand is None:
        # Soft-IK extension damping on non-grip arm reaches: eases smoothly across the top 5% of
        # reach instead of hard-clamping and popping into a locked elbow, while staying exact when
        # the target is already where the wrist sits.
        soft_start = max(0.95 * full, (w - s).length)
        if d.length > soft_start and full - 1e-4 > soft_start + 1e-5:
            soft = full - 1e-4 - soft_start
            dist = soft_start + soft * (1.0 - math.exp(-(d.length - soft_start) / soft))
    line = d.normalized()
    hint = (pole if pole is not None else e) - s
    bend = hint - line * hint.dot(line)
    if bend.length < 1e-6:
        bend = (e - s) - line * (e - s).dot(line)
    if bend.length < 1e-6:
        bend = line.orthogonal()
    bend.normalize()
    x = (a * a - b * b + dist * dist) / (2 * dist)
    radius = math.sqrt(max(a * a - x * x, 0.0))
    goal = s + line * dist
    carrier = twist if twist is not None else sh
    bones = arm.data.bones

    def carried_hinge():
        # The hinge as the upper bone carries it (the rig's own lower bone may be rolled off it).
        r = from_rest(arm, carrier.name)
        return (r @ (bones[f"{mid}_{side}"].matrix_local.to_3x3() @ axis_local)).normalized()

    def plane_roll(upper_from, joint_at, end_at, hinge_now):
        """How far the upper bone must roll, after swinging from <upper_from> to point at
        <joint_at>, for its hinge to lie square to the plane it bends in towards <end_at>."""
        up_v = (joint_at - s).normalized()
        nrm = up_v.cross(end_at - joint_at)
        if nrm.length < 1e-6:
            return 0.0
        h = upper_from.rotation_difference(joint_at - s) @ hinge_now
        h -= up_v * h.dot(up_v)
        if h.length < 1e-6:
            return 0.0
        h.normalize()
        nrm.normalize()
        return math.atan2(h.cross(nrm).dot(up_v), h.dot(nrm))

    def fold_deg(joint_at, end_at):
        return math.degrees((joint_at - s).angle(end_at - joint_at)) if (end_at - joint_at).length > 1e-6 else 0.0

    hinge0 = carried_hinge()
    # The pose's own offset of its hinge from its bending plane, kept as it is where the pose is
    # bent (from 25 degrees on arms, 35 on legs). A limb nearly straight hardly says which plane it
    # bends in, so its offset is discarded as the limb bends further (fully by 20 degrees more),
    # keeping a deeply bent knee or elbow in its own hinge plane.
    fold0 = fold_deg(e, w)
    offset = plane_roll(e - s, e, w, hinge0) if fold0 > 5.0 else 0.0
    trust_lo = 5.0 if top == "Shoulder" else 15.0
    trust = max(0.0, min(1.0, (fold0 - trust_lo) / 20.0))

    def offset_for(joint_at):
        change = max(0.0, min(1.0, abs(fold_deg(joint_at, goal) - fold0) / 20.0))
        return offset * (1.0 - (1.0 - trust) * change)

    def roll_needed(joint_at):
        return wrap_angle(plane_roll(e - s, joint_at, goal, hinge0) - offset_for(joint_at))

    side_b = line.cross(bend).normalized()
    joint = s + line * x + bend * radius
    if top == "Shoulder" and radius > 1e-4 and not pole_lock:
        strain = grip_strain(arm, side, s, goal, offset * trust, hand, weight) if hand is not None and weight > 0.0 else None
        chest = from_rest(arm, "Chest_M")
        last = memo.get("elbow") if memo is not None else None
        step, near_home = math.radians(6.0), None
        home_way = (s + line * x + bend * radius - s).normalized()
        if last is not None and weight < memo.get("weight", weight):
            # Letting go, the elbow comes home in step with the grip's weight: no further from
            # where the pole puts it than its share of how far out it was as the grip began to
            # let go, so it is home when the weight is gone. Left to the grip's pull, which wanes
            # only at the very end, it would stay out and rush home over the last frames.
            if "release" not in memo:
                memo["release"] = ((chest @ last).angle(home_way), memo["weight"])
            out, held = memo["release"]
            near_home = out * weight / held + math.radians(0.5)
            step = max(step, (chest @ last).angle(home_way) - near_home + math.radians(0.5))
        elif memo is not None:
            memo.pop("release", None)

        trunk = (arm.pose.bones["Root_M"].head.copy(), arm.pose.bones["Neck_M"].head.copy(),
                 0.16 + float(elbow_clear)) if elbow_clear > 0.0 else None

        def eval_ph(ph):
            at = s + line * x + (bend * math.cos(ph) + side_b * math.sin(ph)) * radius
            cost = abs(ph) + 3.0 * max(0.0, abs(roll_needed(at)) - math.radians(60.0))
            if strain is not None:
                cost += strain(at)
            if trunk is not None:
                ta, tb, trad = trunk
                tab = tb - ta
                tlen2 = max(tab.length_squared, 1e-9)
                for pt in (at, s.lerp(at, 0.5), at.lerp(goal, 0.5)):
                    tu = max(0.0, min(1.0, (pt - ta).dot(tab) / tlen2))
                    td = (pt - (ta + tab * tu)).length
                    if td < trad:
                        cost += 40.0 * (trad - td)
            miss = 0.0
            if last is not None:
                away = (chest @ last).angle(at - s)
                miss = max(0.0, away - step) + (max(0.0, (at - s).angle(home_way) - near_home) if near_home is not None else 0.0)
                cost += 1.5 * away
            return cost, miss, at

        best, nearest = None, None
        for k in range(-48, 49):
            ph = math.radians(2.5 * k)
            cost, miss, at = eval_ph(ph)
            if nearest is None or miss < nearest[0] or (miss == nearest[0] and cost < nearest[1]):
                nearest = (miss, cost, ph, at)
            if miss > 0.0:
                continue
            if best is None or cost < best[0]:
                best = (cost, ph, at)
        # Fine pass at 0.25 degrees around the coarse winner to remove grid step jitter.
        centre = best[1] if best is not None else nearest[2]
        for kf in range(-10, 11):
            ph = centre + math.radians(0.25 * kf)
            cost, miss, at = eval_ph(ph)
            if nearest is None or miss < nearest[0] or (miss == nearest[0] and cost < nearest[1]):
                nearest = (miss, cost, ph, at)
            if miss > 0.0:
                continue
            if best is None or cost < best[0]:
                best = (cost, ph, at)
        joint = best[2] if best is not None else nearest[3]
        if memo is not None:
            memo["elbow"] = (chest.inverted() @ (joint - s)).normalized()
            memo["weight"] = weight
    roll = roll_needed(joint)
    # Taken in as the limb bends (fully from 25 degrees): a near-straight limb hardly says which
    # plane it bends in.
    roll *= max(0.0, min(1.0, (fold_deg(joint, goal) - 5.0) / 20.0))
    upper = (joint - s).normalized()
    if top == "Hip" and abs(roll) > 1e-5:
        # Keep hip internal/external rotation within anatomical range (+/-40 deg, never pushing a
        # pose that starts outside range further out) so discarding a straight-leg hinge offset
        # during a walk cannot over-twist HipPart1.
        rp_0 = from_rest(arm, "Root_M")
        ax_h = (bones[f"Knee_{side}"].head_local - bones[f"Hip_{side}"].head_local).normalized()

        def hip_turn_deg():
            q_ht = (rp_0.inverted() @ from_rest(arm, carrier.name)).to_quaternion()
            return (math.degrees(twist_angle(q_ht, ax_h)) + 180.0) % 360.0 - 180.0

        ht_start = hip_turn_deg()
        turn_about(sh, (e - s).rotation_difference(joint - s), s)
        ht_swung = hip_turn_deg()
        lo_ht, hi_ht = min(-40.0, ht_start), max(40.0, ht_start)
        want_ht = ht_swung + math.degrees(roll)
        clamped_ht = max(lo_ht, min(hi_ht, want_ht))
        roll = math.radians(clamped_ht - ht_swung)
    else:
        turn_about(sh, (e - s).rotation_difference(joint - s), s)
    share = TWIST_SHARE if twist is not None else 0.0
    turn_about(sh, Quaternion(upper, roll * (1.0 - share)), s)
    if twist is not None:
        turn_about(twist, Quaternion(upper, roll * share), twist.head.copy())
    e, w = el.head.copy(), wr.head.copy()
    hinge = carried_hinge()
    upper_now = (e - sh.head).normalized()
    if (w - e).length > 1e-6 and (goal - e).length > 1e-6:
        def fold_of(v):
            v = v.normalized()
            return math.atan2(upper_now.cross(v).dot(hinge), upper_now.dot(v))
        bent = fold_of(w - e)
        lo = min(math.radians(-5.0), bent)
        hi = max(math.radians(fold_max), bent)
        new = max(lo, min(hi, fold_of(goal - e)))
        turn_about(el, Quaternion(hinge, new - bent), e)
    # A hinge the pose keeps off its bending plane folds the lower bone a little out of the plane
    # the reach was worked out in, so the end lands beside the goal. The whole limb pivots at the
    # top joint onto it, every joint's angle kept (none where the end is already there).
    w = wr.head.copy()
    if (w - sh.head).length > 1e-6 and (goal - sh.head).length > 1e-6:
        turn_about(sh, (w - sh.head).rotation_difference(goal - sh.head), sh.head.copy())


def anat_hand(wrist, turn, weight):
    """Turn a hand towards the armature-space <turn> as a forearm and wrist can: the hand's roll
    about the forearm (pronation, at most WRIST["turn"] off the pose) mostly carried by the
    forearm's twist bone, the rest of the turn bent at the wrist within its flexion and its
    narrower sideways (thumb and little finger) range."""
    arm, side = wrist.id_data, wrist.name.rsplit("_", 1)[1]
    el = arm.pose.bones[f"Elbow_{side}"]
    part = arm.pose.bones.get(f"ElbowPart1_{side}")
    fore = (wrist.head - el.head).normalized()
    start_flex, start_dev = wrist_bend(arm, side)
    goal = turn.copy()
    now = wrist.matrix.to_quaternion()
    goal.make_compatible(now)
    roll = wrap_angle(twist_angle(goal @ now.inverted(), fore))
    lim = math.radians(WRIST["turn"])
    roll = max(-lim, min(lim, roll)) * weight
    if part is not None:
        turn_about(part, Quaternion(fore, roll * TWIST_SHARE), part.head.copy())
    # The rest of the way, at the wrist, eased in.
    now = wrist.matrix.to_quaternion()
    goal.make_compatible(now)
    wrist.matrix = Matrix.LocRotScale(wrist.matrix.translation, now.slerp(goal, weight), wrist.matrix.to_scale())
    bpy.context.view_layer.update()
    # Within the wrist's range: flexion towards the palm, extension back, and the narrower bend
    # towards the thumb or the little finger, each against the forearm. Keep a 0.5 degree inner
    # buffer so clamped poses stay strictly inside the range after rounding.
    bones = arm.data.bones
    _, across = rest_knuckles(arm, side)
    palm = rest_palm(arm, side)
    fr = (el.matrix.to_3x3().normalized() @ bones[el.name].matrix_local.to_3x3().inverted()).normalized()
    if part is not None:
        fr = (part.matrix.to_3x3().normalized() @ bones[part.name].matrix_local.to_3x3().inverted()).normalized()
    p_f, a_f = (fr @ palm).normalized(), (fr @ across).normalized()
    lo_f, hi_f = min(-WRIST["ext"] + 0.5, start_flex), max(WRIST["flex"] - 0.5, start_flex)
    lo_d, hi_d = min(-WRIST["little"] + 0.5, start_dev), max(WRIST["thumb"] - 0.5, start_dev)
    # A few rounds: bending the hand back towards its range one way moves it the other way too
    # when it is bent both ways at once.
    for _ in range(6):
        hand = (arm.pose.bones[f"MiddleFinger1_{side}"].head - wrist.head).normalized()
        flex = math.degrees(math.atan2(hand.dot(p_f), hand.dot(fore)))
        dev = math.degrees(math.asin(max(-1.0, min(1.0, hand.dot(a_f)))))
        back_flex = max(lo_f, min(hi_f, flex)) - flex
        back_dev = max(lo_d, min(hi_d, dev)) - dev
        if abs(back_flex) < 0.25 and abs(back_dev) < 0.25:
            break
        if abs(back_flex) > 1e-3:
            turn_about(wrist, Quaternion(fore.cross(p_f).normalized(), math.radians(back_flex)), wrist.head.copy())
        if abs(back_dev) > 1e-3:
            turn_about(wrist, Quaternion(fore.cross(a_f).normalized(), math.radians(back_dev) * 1.3), wrist.head.copy())


def grip_strain(arm, side, s, goal, offset, hand, weight):
    """How far past their ranges a grip (the hand turned to armature-space <hand>, the wrist at
    <goal>) puts an arm whose elbow is at a given point, as a function of that point (radians
    over, by <weight>): the forearm's turn from neutral past 80 degrees either way, the wrist past
    its flexion and sideways range, the shoulder's humeral rotation past 75 degrees (harder past
    85) and the shoulder reaching back past 50 degrees. The hinge goes where anat_reach rolls it
    (square to the bending plane, off it by the pose's own <offset>), and neutral is the rig's rest
    (arms out, palms down, thumbs forward)."""
    bones = arm.data.bones
    w0, e0 = bones[f"Wrist_{side}"].head_local, bones[f"Elbow_{side}"].head_local

    def signed(a, b, about):
        a = a - about * a.dot(about)
        b = b - about * b.dot(about)
        return math.atan2(a.cross(b).dot(about), a.dot(b))

    fo0 = (w0 - e0).normalized()
    palm0 = rest_palm(arm, side)
    neutral = signed(bones[f"Elbow_{side}"].matrix_local.to_3x3() @ HINGE["Elbow"][0], palm0, fo0)
    fing0, across0 = rest_knuckles(arm, side)
    to_hand = hand.to_matrix() @ bones[f"Wrist_{side}"].matrix_local.to_3x3().inverted()
    palm, fing, across = (to_hand @ palm0).normalized(), (to_hand @ fing0).normalized(), (to_hand @ across0).normalized()
    up, _, ahead = body_axes(arm)
    chest = from_rest(arm, "Chest_M")
    up, ahead = (chest @ up).normalized(), (chest @ ahead).normalized()
    # Neutral upper-arm direction and elbow hinge in the chest's rest frame, matching how
    # humeral rotation is measured by minimal swing off neutral.
    rc_inv = bones["Chest_M"].matrix_local.to_3x3().normalized().inverted()
    u_ref = (rc_inv @ (e0 - bones[f"Shoulder_{side}"].head_local)).normalized()
    h_ref = (rc_inv @ (bones[f"Elbow_{side}"].matrix_local.to_3x3() @ HINGE["Elbow"][0])).normalized()
    chi = arm.pose.bones["Chest_M"].matrix.to_3x3().normalized().inverted()

    def over(v, lo, hi):
        return max(0.0, v - math.radians(hi), math.radians(lo) - v)

    def strain(at):
        u = (at - s).normalized()
        fo = goal - at
        if fo.length < 1e-6:
            return 0.0
        fo.normalize()
        nrm = u.cross(fo)
        if nrm.length < 1e-6:
            return 0.0
        hinge = Quaternion(u, -offset) @ nrm.normalized()
        turn = wrap_angle(signed(hinge, palm, fo) - neutral)
        p_f = palm - fo * palm.dot(fo)
        a_f = across - fo * across.dot(fo)
        flex = math.atan2(fing.dot(p_f.normalized()), fing.dot(fo)) if p_f.length > 1e-6 else 0.0
        dev = math.asin(max(-1.0, min(1.0, fing.dot(a_f.normalized())))) if a_f.length > 1e-6 else 0.0
        back = math.atan2(-u.dot(ahead), -u.dot(up))
        u_c = (chi @ u).normalized()
        eh_c = (chi @ hinge).normalized()
        hum = signed(u_ref.rotation_difference(u_c) @ h_ref, eh_c, u_c)
        return weight * (3.0 * over(turn, -80.0, 80.0)
                         + 2.0 * over(flex, 10.0 - WRIST["ext"], WRIST["flex"] - 10.0)
                         + 2.0 * over(dev, 4.0 - WRIST["little"], WRIST["thumb"] - 4.0)
                         + 2.0 * over(back, -180.0, 50.0)
                         + 3.5 * over(hum, -75.0, 75.0)
                         + 6.0 * over(hum, -85.0, 85.0))
    return strain


def wrist_bend(arm, side):
    """A hand's flexion (+ towards the palm) and sideways bend (+ towards the thumb) against its
    forearm (as the forearm's twist bone carries it), in degrees."""
    el, wr = arm.pose.bones[f"Elbow_{side}"], arm.pose.bones[f"Wrist_{side}"]
    part = arm.pose.bones.get(f"ElbowPart1_{side}") or el
    _, across = rest_knuckles(arm, side)
    fr = from_rest(arm, part.name)
    fore = (wr.head - el.head).normalized()
    hand = (arm.pose.bones[f"MiddleFinger1_{side}"].head - wr.head).normalized()
    p_f, a_f = (fr @ rest_palm(arm, side)).normalized(), (fr @ across).normalized()
    return (math.degrees(math.atan2(hand.dot(p_f), hand.dot(fore))),
            math.degrees(math.asin(max(-1.0, min(1.0, hand.dot(a_f))))))


def ankle_dorsi_deg(arm, side):
    """A foot's dorsiflexion (+ toes up, - plantarflexion) against its shin, in degrees."""
    kn = arm.pose.bones.get(f"KneePart1_{side}") or arm.pose.bones[f"Knee_{side}"]
    an, to = arm.pose.bones[f"Ankle_{side}"], arm.pose.bones[f"Toes_{side}"]
    _, _, fwd = body_axes(arm)
    shin = (an.head - arm.pose.bones[f"Knee_{side}"].head).normalized()
    foot = (to.head - an.head).normalized()
    shin_fwd = from_rest(arm, kn.name) @ fwd
    shin_fwd = (shin_fwd - shin * shin_fwd.dot(shin)).normalized()
    return math.degrees(math.atan2(foot.dot(-shin), foot.dot(shin_fwd))), shin, shin_fwd


def set_toe_ext(arm, side, deg, axis=None):
    """Set the toes' upward extension at the ball of the foot to <deg> degrees (within ANKLE toes),
    starting from the toes' rest orientation on the ankle. Uses the foot's own forward and up axes
    so mirrored leaf bone tails never invert or skip the bend."""
    deg = max(0.0, min(ANKLE["toes"], float(deg)))
    an, to = arm.pose.bones[f"Ankle_{side}"], arm.pose.bones[f"Toes_{side}"]
    up, left, fwd = body_axes(arm)
    to.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()
    if deg < 0.25:
        return
    if axis is None:
        r_an = from_rest(arm, an.name)
        axis = (r_an @ left).normalized()
    r_an = from_rest(arm, an.name)
    an_up = (r_an @ up).normalized()
    for sgn in (1.0, -1.0):
        turn_about(to, Quaternion(axis, math.radians(sgn * deg)), to.head.copy())
        if (from_rest(arm, to.name) @ fwd).dot(an_up) >= 0.0:
            break
        turn_about(to, Quaternion(axis, math.radians(-sgn * deg)), to.head.copy())


def foot_limits(arm, side, allow_toes=True):
    """Keep a foot within the ankle's range against the shin (up 20, down 50, roll 35), and bend
    the toes up at the ball of the foot where a raised heel would drive the toe pad into the
    ground."""
    an, to = arm.pose.bones[f"Ankle_{side}"], arm.pose.bones[f"Toes_{side}"]
    pitch, shin, shin_fwd = ankle_dorsi_deg(arm, side)
    back = max(-ANKLE["down"] + 0.5, min(ANKLE["up"] - 0.5, pitch)) - pitch
    if abs(back) > 1e-3:
        axis = shin_fwd.cross(-shin).normalized()
        turn_about(an, Quaternion(axis, math.radians(back)), an.head.copy())
    # Clamp ankle inversion/eversion roll within ANKLE["roll"] against the shin.
    kn = arm.pose.bones.get(f"KneePart1_{side}") or arm.pose.bones[f"Knee_{side}"]
    db = arm.data.bones
    ax_r = (db[f"Toes_{side}"].head_local - db[f"Ankle_{side}"].head_local).normalized()

    def ankle_roll_deg():
        q_ar = (from_rest(arm, kn.name).inverted() @ from_rest(arm, an.name)).to_quaternion()
        return (math.degrees(twist_angle(q_ar, ax_r)) + 180.0) % 360.0 - 180.0

    ar = ankle_roll_deg()
    lim_r = ANKLE["roll"] - 1.0
    if abs(ar) > lim_r:
        foot_ax = (to.head - an.head).normalized()
        need_r = max(-lim_r, min(lim_r, ar)) - ar
        turn_about(an, Quaternion(foot_ax, math.radians(need_r)), an.head.copy())
        if abs(ankle_roll_deg()) > abs(ar):
            turn_about(an, Quaternion(foot_ax, math.radians(-2.0 * need_r)), an.head.copy())
    if not allow_toes:
        return
    # Measure how far the heel has lifted above flat relative to the ball, using world up rather
    # than the leaf bone's tail (which points up on one side of this rig).
    world = arm.matrix_world
    ball_w, ank_w = world @ to.head, world @ an.head
    if ball_w.z < 0.06:
        rest_b = arm.data.bones
        r_vec = rest_b[f"Ankle_{side}"].head_local - rest_b[f"Toes_{side}"].head_local
        up_a = body_axes(arm)[0]
        r_flat = (r_vec - up_a * r_vec.dot(up_a)).length
        rest_slope = math.degrees(math.atan2(r_vec.dot(up_a), r_flat)) if r_flat > 1e-6 else 0.0
        now_vec = ank_w - ball_w
        now_flat = math.hypot(now_vec.x, now_vec.y)
        now_slope = math.degrees(math.atan2(now_vec.z, now_flat)) if now_flat > 1e-6 else 90.0
        lift_deg = max(0.0, now_slope - rest_slope - 3.0)
        if lift_deg > 1.0:
            set_toe_ext(arm, side, lift_deg)


def is_donor(action):
    """A donor clip animates the donor's own cloth, not the coat (spec "coat"), so the thighs go
    through the coat unless swing_coat moves it."""
    return coat is not None and not animates(action, coat["chains"]["L"][0][0])


def swing_coat(arm, length):
    """Swing each coat chain about its root with its thigh, frame by frame, in the coat parent's
    frame: the thigh's swing from rest, a share of it by the chain's position. A flap the leg
    pushes into follows it closely, the one it swings away from only a little."""
    bones = arm.data.bones
    parent = coat["parent"]
    rest_s1 = bones[parent].matrix_local.to_3x3()
    forward = (rest_s1.inverted() @ Vector((0, 0, 1))).normalized()
    for f in range(1, length + 1):
        scene.frame_set(f)
        s1 = arm.pose.bones[parent].matrix.to_quaternion()
        to_s1 = s1.to_matrix().inverted()
        for side, chains in coat["chains"].items():
            hip, knee = arm.pose.bones[f"Hip_{side}"], arm.pose.bones[f"Knee_{side}"]
            now = (to_s1 @ (knee.head - hip.head)).normalized()
            rest = (rest_s1.inverted() @ (bones[f"Knee_{side}"].head_local - bones[f"Hip_{side}"].head_local)).normalized()
            swing = rest.rotation_difference(now)
            ahead = (now - rest).dot(forward) > 0
            for name, where in chains:
                pb = arm.pose.bones.get(name)
                if pb is None:
                    continue
                q_s1 = Quaternion().slerp(swing, coat["follow"][where][0 if ahead else 1])
                # The turn in Spine1's frame, carried to armature space.
                turn_about(pb, s1 @ q_s1 @ s1.inverted(), pb.head.copy())
                key_pose(pb, f)


def reach(arm, side, target, pole=None, hinge=False, limb=("Shoulder", "Elbow", "Wrist"), hand=None, weight=1.0, memo=None, pole_lock=False, elbow_clear=0.0):
    """Two-bone IK in armature space: bend the arm (Shoulder, Elbow) so the wrist reaches <target>,
    with the elbow towards <pole>, or on the side the clip already bends it to. The rig's bone
    tails do not point at their children, so Blender's own IK, which reaches with tails, does
    not fit it. Each bone takes the shortest turn, which leaves the upper arm's roll to chance and
    can fold the forearm against the elbow. <hinge> rolls the upper arm about itself first, so
    the forearm folds the way the rig's elbow folds at rest. <limb> names another chain of
    two (Hip, Knee, Ankle bends a leg to plant its foot)."""
    if ANAT["on"] and limb[1] in HINGE:
        # <hand>, <weight>, <memo>, <pole_lock> and <elbow_clear> are for an anatomical reach only.
        anat_reach(arm, side, target, pole, limb, hand, weight, memo, pole_lock, elbow_clear)
        return
    sh, el, wr = (arm.pose.bones[f"{n}_{side}"] for n in limb)
    s, e, w = sh.head.copy(), el.head.copy(), wr.head.copy()
    a, b = (e - s).length, (w - e).length
    d = target - s
    dist = min(max(d.length, abs(a - b) + 1e-4), a + b - 1e-4)
    axis = d.normalized()
    hint = (pole if pole is not None else e) - s
    bend = hint - axis * hint.dot(axis)
    if bend.length < 1e-5:
        bend = Vector((0, -1, 0)) - axis * axis.dot(Vector((0, -1, 0)))
    bend.normalize()
    x = (a * a - b * b + dist * dist) / (2 * dist)
    elbow = s + axis * x + bend * math.sqrt(max(a * a - x * x, 0.0))
    turn_about(sh, (e - s).rotation_difference(elbow - s), s)
    if hinge:
        bones = arm.data.bones
        rest = bones[sh.name].matrix_local.to_3x3().inverted()
        upper = rest @ (bones[el.name].head_local - bones[sh.name].head_local)
        fore = rest @ (bones[wr.name].head_local - bones[el.name].head_local)
        fold = fore - upper * (fore.dot(upper) / upper.length_squared)
        u = (elbow - s).normalized()
        now = sh.matrix.to_3x3().normalized() @ fold
        now -= u * now.dot(u)
        want = s + axis * dist - elbow
        want -= u * want.dot(u)
        if now.length > 1e-6 and want.length > 1e-6:
            sign = 1.0 if now.cross(want).dot(u) > 0 else -1.0
            turn_about(sh, Quaternion(u, sign * now.angle(want)), s)
    e, w = el.head.copy(), wr.head.copy()
    turn_about(el, (w - e).rotation_difference(s + axis * dist - e), e)


def bend_elbow(arm, side, degrees):
    """Bend an elbow <degrees> further about its own hinge (HINGE), the axis the rig's poses fold
    it about, so the bend is exact and never folds the arm backwards."""
    el = arm.pose.bones[f"Elbow_{side}"]
    el.matrix_basis = el.matrix_basis @ Quaternion(HINGE["Elbow"][0], math.radians(degrees)).to_matrix().to_4x4()
    bpy.context.view_layer.update()


def frame_of(a, b):
    """An orthonormal turn whose x is <a> and whose y is <b> made square to it."""
    x = a.normalized()
    y = (b - x * x.dot(b)).normalized()
    return Matrix((x, y, x.cross(y))).transposed()


def rest_palm(arm, side):
    """The way the palm faces at rest: square to the knuckles and the thumb side, on the side the
    middle finger curls to."""
    bones = arm.data.bones
    w, mid, idx = (bones[f"{n}_{side}"].head_local for n in ("Wrist", "MiddleFinger1", "IndexFinger1"))
    fingers, across = (mid - w).normalized(), idx - mid
    normal = fingers.cross(across - fingers * fingers.dot(across)).normalized()
    tip = bones[f"MiddleFinger1_{side}"]
    while tip.children:
        tip = tip.children[0]
    curl = (tip.tail_local if tip.tail_local != tip.head_local else tip.head_local) - mid
    return normal if (curl - fingers * fingers.dot(curl)).dot(normal) >= 0 else -normal


def hand_turn(arm, side, fingers, thumb=None, palm=None):
    """The wrist's turn in armature space that points the knuckles along <fingers>, with the thumb
    side of the palm towards <thumb> or the palm facing <palm>, measured from the hand at rest
    (wrist to middle knuckle, middle knuckle to index knuckle)."""
    bones = arm.data.bones
    w, mid, idx = (bones[f"{n}_{side}"].head_local for n in ("Wrist", "MiddleFinger1", "IndexFinger1"))
    if palm is not None:
        turn = frame_of(fingers, palm) @ frame_of(mid - w, rest_palm(arm, side)).inverted()
    else:
        turn = frame_of(fingers, thumb) @ frame_of(mid - w, idx - mid).inverted()
    return (turn @ bones[f"Wrist_{side}"].matrix_local.to_3x3()).to_quaternion()


def forearm_twist(arm, side, turn):
    """How far a wrist turn <turn> (armature space) rolls the hand about the forearm against the
    elbow bone, in degrees from how the rig holds them at rest."""
    el, wr = arm.pose.bones[f"Elbow_{side}"], arm.pose.bones[f"Wrist_{side}"]
    bones = arm.data.bones
    rest = bones[el.name].matrix_local.to_3x3().inverted() @ bones[wr.name].matrix_local.to_3x3()
    frame = el.matrix.to_3x3().normalized()
    d = (rest.inverted() @ frame.inverted() @ turn.to_matrix()).to_quaternion()
    axis = (frame.inverted() @ (wr.head - el.head)).normalized()
    return (math.degrees(twist_angle(d, axis)) + 180.0) % 360.0 - 180.0


def within_twist(arm, side, turn, limit):
    """Turn the hand about its own knuckle line, by as little as will do, until the forearm's
    twist is within <limit> degrees. A hand set to a grip's palm direction alone can ask for a
    forearm turned half round, which the skin shows as a wrung wrist."""
    bones = arm.data.bones
    w, mid = (bones[f"{n}_{side}"].head_local for n in ("Wrist", "MiddleFinger1"))
    knuckles = turn.to_matrix() @ (bones[f"Wrist_{side}"].matrix_local.to_3x3().inverted() @ (mid - w))
    best = None
    for step in sorted(range(-180, 181, 5), key=abs):
        q = Quaternion(knuckles.normalized(), math.radians(step)) @ turn
        t = abs(forearm_twist(arm, side, q))
        if t <= limit:
            return q
        if best is None or t < best[0]:
            best = (t, q)
    return best[1]


def hold(arm, prop_obj, grips, length, on_bone=None):
    """Bring the carrier's hands onto a prop's grip points, frame by frame. A grip given as a
    whole placement (a Matrix) also turns the hand to it, and so does one with a hand direction.
    With <on_bone> the grips ride that bone of the prop, moved from its rest."""
    to_arm = arm.matrix_world.inverted()
    miss = {side: 0.0 for side in grips}
    for f in range(1, length + 1):
        scene.frame_set(f)
        to_carrier = to_arm @ prop_obj.matrix_world
        if on_bone is not None:
            to_carrier = to_carrier @ prop_obj.pose.bones[on_bone].matrix @ prop_obj.data.bones[on_bone].matrix_local.inverted()
        for side, local in grips.items():
            turn, pole = None, None
            if isinstance(local, Matrix):
                placed = to_carrier @ local
                target, turn = placed.translation, placed.to_quaternion()
            elif isinstance(local, dict) and "whole" in local:
                placed = to_carrier @ local["whole"]
                target, turn, pole = placed.translation, placed.to_quaternion(), to_carrier @ local["elbow"]
                if "push" in local:
                    pole = pole + to_arm.to_3x3() @ local["push"]
            elif isinstance(local, dict):
                target = to_carrier @ local["at"]
                if "pole" in local:
                    pole = to_carrier @ local["pole"]
            else:
                target = to_carrier @ local
            reach(arm, side, target, pole, hinge=isinstance(local, dict) and local.get("hinge", False))
            if isinstance(local, dict) and "whole" not in local:
                rot = to_carrier.to_3x3()
                if isinstance(local["fingers"], str):
                    # "forearm": the knuckles carry on along the forearm and the hand only
                    # twists to bring the palm round, so the wrist does not bend.
                    pb = arm.pose.bones
                    fingers = pb[f"Wrist_{side}"].head - pb[f"Elbow_{side}"].head
                else:
                    fingers = rot @ local["fingers"]
                turn = hand_turn(arm, side, fingers,
                                 thumb=rot @ local["thumb"] if "thumb" in local else None,
                                 palm=rot @ local["palm"] if "palm" in local else None)
            miss[side] = max(miss[side], (arm.pose.bones[f"Wrist_{side}"].head - target).length)
            names = ["Shoulder", "Elbow"]
            if turn is not None and isinstance(local, dict) and "twist_limit" in local:
                turn = within_twist(arm, side, turn, local["twist_limit"])
                # The forearm's twist bone takes half the roll, so the skin turns along the
                # forearm rather than all at the wrist.
                el, part = arm.pose.bones[f"Elbow_{side}"], arm.pose.bones[f"ElbowPart1_{side}"]
                along = (arm.pose.bones[f"Wrist_{side}"].head - el.head).normalized()
                turn_about(part, Quaternion(along, math.radians(forearm_twist(arm, side, turn) / 2.0)), el.head)
                names.append("ElbowPart1")
            if turn is not None:
                wr = arm.pose.bones[f"Wrist_{side}"]
                wr.matrix = Matrix.LocRotScale(wr.head.copy(), turn, wr.matrix.to_scale())
                bpy.context.view_layer.update()
                names.append("Wrist")
            for n in names:
                key_pose(arm.pose.bones[f"{n}_{side}"], f)
            if isinstance(local, dict) and local.get("close"):
                c = local["close"]
                key = (arm.name, c["clip"], c.get("of", arm.name), c.get("frame", 1))
                for n in close_fingers(arm, side, closed_hands[key], float(c.get("weight", 1.0))):
                    key_pose(arm.pose.bones[n], f)
            elif isinstance(local, dict) and "flat" in local:
                for n in flat_fingers(arm, side, float(local["flat"])):
                    key_pose(arm.pose.bones[n], f)
    # How far a hand fell short of its grip at worst (out of the arm's reach).
    return miss


def lower_knees(arm, share, length):
    """Take back a share of each thigh's forward swing from rest, frame by frame, so the knees
    rise less. The donor's run lifts the thighs higher than the coat's skirt can follow."""
    for f in range(1, length + 1):
        scene.frame_set(f)
        for hip in take_back_thighs(arm, share):
            key_pose(hip, f)


def take_back_thighs(arm, share, ramp=None):
    """Take back <share> of each thigh's forward swing from rest in the pose as it stands, and
    return the hips turned. With <ramp> the share grows from nothing until the thigh's line has
    come that far forward of rest (in lengths of the line), so a thigh just ahead of rest is
    barely turned."""
    bones = arm.data.bones
    pelvis = arm.pose.bones["Root_M"].matrix.to_quaternion()
    rest_pelvis = bones["Root_M"].matrix_local.to_quaternion()
    forward = pelvis @ rest_pelvis.inverted() @ Vector((0.0, 0.0, 1.0))  # the rig faces +Z at rest
    turned = []
    for side in ("L", "R"):
        hip, knee = arm.pose.bones[f"Hip_{side}"], arm.pose.bones[f"Knee_{side}"]
        now = knee.head - hip.head
        rest = pelvis @ rest_pelvis.inverted() @ (bones[f"Knee_{side}"].head_local - bones[f"Hip_{side}"].head_local)
        ahead = (now.normalized() - rest.normalized()).dot(forward)
        if ahead <= 0:
            continue
        swing = rest.rotation_difference(now)
        weight = share if ramp is None else share * min(1.0, ahead / ramp)
        turn_about(hip, Quaternion().slerp(swing, weight).inverted(), hip.head.copy())
        turned.append(hip)
    return turned


def anchor_root(arm, turn):
    """Carry a member's whole take by a placement in the team's frame: every key of her root
    bone, location and rotation together."""
    act = arm.animation_data.action
    rest = arm.data.bones["root"].matrix_local
    world = arm.matrix_world.copy()
    into = rest.inverted() @ world.inverted() @ turn @ world @ rest
    locs = {fc.array_index: fc for fc in fcurves(act) if fc.data_path == 'pose.bones["root"].location'}
    rots = {fc.array_index: fc for fc in fcurves(act) if fc.data_path == 'pose.bones["root"].rotation_quaternion'}
    frames = sorted({kp.co.x for fc in list(locs.values()) + list(rots.values()) for kp in fc.keyframe_points})
    prev = None
    for f in frames:
        loc = Vector([locs[i].evaluate(f) if i in locs else 0.0 for i in range(3)])
        rot = Quaternion([rots[i].evaluate(f) if i in rots else (1.0 if i == 0 else 0.0) for i in range(4)])
        nloc, nrot, _ = (into @ Matrix.LocRotScale(loc, rot, None)).decompose()
        if prev is not None:
            nrot.make_compatible(prev)
        prev = nrot
        for curves, values in ((locs, nloc), (rots, nrot)):
            for i, fc in curves.items():
                kp = next(k for k in fc.keyframe_points if k.co.x == f)
                kp.co.y = kp.handle_left.y = kp.handle_right.y = values[i]
    for fc in list(locs.values()) + list(rots.values()):
        fc.update()


def torso_axes(arm, sway):
    """The body's up, forward and left in armature space, read off the "frame" bone (Chest_M:
    its X points up the spine, its Y forward and its Z to her left), so a swing is measured and
    made about her own side axis however far the run leans or turns her."""
    m = arm.pose.bones[sway.get("frame", "Chest_M")].matrix.to_3x3().normalized()
    return m.col[0].normalized(), m.col[1].normalized(), m.col[2].normalized()


def fore_angle(d, up, ahead):
    """How far a limb line points forward of straight down, in the body's own frame."""
    return math.atan2(d.dot(ahead), -d.dot(up))


def sway_angles(arm, sway, length):
    """The donor clip's swing of an upper arm, frame by frame: the angle, about her side axis,
    of the line from "bone" to "child" forward of straight down."""
    out = []
    for f in range(1, length + 1):
        scene.frame_set(f)
        up, ahead, _ = torso_axes(arm, sway)
        d = arm.pose.bones[sway["child"]].head - arm.pose.bones[sway["bone"]].head
        out.append(fore_angle(d, up, ahead))
    return out


def apply_sway(arm, sway, angles, length):
    """Turn an arm held in another pose (the spotter's idle arm, holding the flag) so it swings
    forward and back about her side axis as a running arm does: about "hang" degrees forward of
    straight down, by a share ("scale") of the donor's swing about its mean, in step with the
    run. Held as it is, an idle arm on a body the run leans forward points out behind her."""
    mean = sum(angles) / len(angles)
    spread = max(abs(a - mean) for a in angles) or 1.0
    pb = arm.pose.bones[sway["bone"]]
    child = arm.pose.bones[sway["child"]]
    hand = arm.pose.bones[sway["hand"]] if "hand" in sway else None
    for f, angle in enumerate(angles, start=1):
        scene.frame_set(f)
        up, ahead, side = torso_axes(arm, sway)
        held = fore_angle(child.head - pb.head, up, ahead)
        if "swing" in sway:
            # The donor's swing paced to an amplitude of its own ("swing", degrees either way):
            # Lind's run pumps her forearms more than her upper arms, which barely swing.
            want = math.radians(sway.get("hang", 10.0) + sway["swing"] * (angle - mean) / spread)
        else:
            want = math.radians(sway.get("hang", 10.0)) + sway.get("scale", 0.25) * (angle - mean)
        # A turn about her left by a positive angle swings a hanging arm back, so forward is -.
        turn_about(pb, Quaternion(side, -(want - held)), pb.head.copy())
        key_pose(pb, f)
        if hand is None:
            continue
        # A running arm is never locked straight: the elbow keeps a bend ("bend", degrees of
        # forearm forward of the upper arm) that deepens as the arm swings forward and opens as
        # it swings back ("bend_swing", degrees at the donor's furthest swing either way), as in
        # a run cycle's arm pump.
        fore = fore_angle(hand.head - child.head, up, ahead)
        bend = sway.get("bend", 20.0) + sway.get("bend_swing", 10.0) * (angle - mean) / spread
        turn_about(child, Quaternion(side, -(want + math.radians(bend) - fore)), child.head.copy())
        key_pose(child, f)


def open_elbows(arm, opening, length):
    """Open elbows held in another pose by a set angle each ("open", degrees per elbow bone,
    "Elbow_L": 15), about the axis square to the upper arm and forearm, so the hands move out
    from the body (the loader's idle hold of the shell, whose wrists and forearms go into her
    coat once the run leans her forward)."""
    for name, deg in opening.items():
        pb = arm.pose.bones[name]
        upper = pb.parent
        hand = pb.children[0] if pb.children else None
        for f in range(1, length + 1):
            scene.frame_set(f)
            a = pb.head - upper.head
            b = (hand.head if hand else pb.tail) - pb.head
            axis = a.cross(b)
            if axis.length < 1e-6:
                continue
            # Turning the forearm about a x b by a positive angle closes the elbow, so open by -deg.
            turn_about(pb, Quaternion(axis.normalized(), -math.radians(deg)), pb.head.copy())
            key_pose(pb, f)


def raise_arms(arm, raising, length):
    """Swing upper arms forward by a set angle each ("raise", degrees per shoulder bone) about
    her side axis (see torso_axes), so hands held low in front come up and out from the coat
    they hang into once the run leans the body forward."""
    for name, deg in raising.items():
        pb = arm.pose.bones[name]
        for f in range(1, length + 1):
            scene.frame_set(f)
            side = torso_axes(arm, {})[2]
            turn_about(pb, Quaternion(side, -math.radians(deg)), pb.head.copy())
            key_pose(pb, f)


def place(arm, mname, mode, in_place, part=None, anchor=None):
    """Put a member where she stands in the team, and return how far her take moved (a
    placement, which a prop following her takes too).

    "formation" (a donor clip, whose root starts at rest): her root takes her idle's location,
    plus the clip's own root travel unless the state is in place. Her idle's facing is left
    out: in the idle each member turns to the camera, while a borrowed state faces the team's
    way. "shift" (a take from another GFL2 scene, the ult): her root keeps the take's motion
    and facing, moved so that she starts on her formation spot. "anchor": the take is carried
    whole, turned and moved, by the placement that sets the state's anchor prop where the
    team's idle has it (the mortar, which stands on the ground and must not move between
    states), so the crew keep their places around it. "nudge" (metres, team frame) then moves a
    member who does not touch the anchor prop (the spotter) nearer the team, and moves a
    "formation" or "shift" member off her spot (two carries that meet as the run sways them).
    "native": left as it is."""
    if mode == "native":
        return Matrix.Identity(4)
    if mode == "anchor":
        turn = Matrix.Translation(Vector(tuple(part.get("nudge", (0.0, 0.0))) + (0.0,))) @ anchor
        anchor_root(arm, turn)
        return turn
    loc = places[mname][0].copy()
    if part is not None and "nudge" in part:
        # The team's frame carried into the root bone's own, the space its location keys are in.
        to_root = (arm.matrix_world @ arm.data.bones["root"].matrix_local).inverted().to_3x3()
        loc += to_root @ Vector(tuple(part["nudge"]) + (0.0,))
    curves = [fc for fc in fcurves(arm.animation_data.action) if fc.data_path == 'pose.bones["root"].location']
    before = (arm.matrix_world @ arm.pose.bones["root"].matrix).translation.copy() if mode == "shift" else None
    for fc in curves:
        base = loc[fc.array_index]
        first = fc.keyframe_points[0].co.y
        for kp in fc.keyframe_points:
            if mode == "shift":
                value = kp.co.y + base - first
            else:
                value = base if in_place else base + kp.co.y
            shift = value - kp.co.y
            kp.co.y = value
            kp.handle_left.y += shift
            kp.handle_right.y += shift
        fc.update()
    if mode != "shift":
        return Matrix.Identity(4)
    scene.frame_set(1)
    return Matrix.Translation((arm.matrix_world @ arm.pose.bones["root"].matrix).translation - before)


baked = {}


def rotation_curves(action, bone):
    """A bone's four rotation_quaternion curves in <action>, or None unless it has all four."""
    found = [None] * 4
    for fc in fcurves(action):
        if fc.data_path == f'pose.bones["{bone}"].rotation_quaternion':
            found[fc.array_index] = fc
    return found if all(found) else None


def breathe(arm, member, how):
    """Lay the member's own idle over a held pose: each named bone turns from the held pose as
    it turns from the idle's first frame, by <scale>. A set-up crew holds its places and only
    breathes and looks about. Rotation only, so nobody shifts off her spot."""
    idle = action_for(arm, spec["formation_clip"][member])
    f0, f1 = idle.frame_range
    span = max(1, int(f1 - f0))
    scale = float(how.get("scale", 1.0))
    posed = arm.animation_data.action
    for bone in how["bones"]:
        own, still = rotation_curves(idle, bone), rotation_curves(posed, bone)
        if own is None or still is None:
            continue
        first = Quaternion([fc.evaluate(f0) for fc in own]).inverted()
        frames = sorted({kp.co.x for fc in still for kp in fc.keyframe_points})
        for frame in frames:
            at = f0 + (int(frame) - 1) % span
            turn = Quaternion().slerp(first @ Quaternion([fc.evaluate(at) for fc in own]), scale)
            q = Quaternion([fc.evaluate(frame) for fc in still]) @ turn
            for i, fc in enumerate(still):
                for kp in fc.keyframe_points:
                    if kp.co.x == frame:
                        kp.co.y = kp.handle_left.y = kp.handle_right.y = q[i]
        for fc in still:
            fc.update()
    print(f"breathe: {member} on her idle")


def build(state):
    name, loop = state["name"], state.get("loop", False)
    default_place = "native" if state.get("native") else "formation"
    length = 1
    uppers, donor, hair = {}, set(), {}
    # A held pose that is not a cycle (the aim hold, a stretch of the ult) loops as a ping-pong:
    # each clip plays its span forwards and then backwards, so the last frame is the first and
    # the loop has no jump. The span is the lead member's ("length_from").
    pingpong = None
    if state.get("pingpong"):
        lead = state["crew"][state["length_from"]]
        lf, ll = clip_span(action_for(members[state["length_from"]], lead["clip"]), lead)
        pingpong = int(ll - lf)
    for member, part in state["crew"].items():
        arm = members[member]
        # "of" plays another member's clip (the crew share one rig): the gunner stands as the
        # spotter does while she carries the barrel.
        action = action_for(members[part["of"]] if "of" in part else arm, part["clip"])
        if action is None:
            raise SystemExit(f"{name}: no clip {part['clip']} on {member}")
        if is_donor(action):
            donor.add(member)
        # "upper" may be a list, held in order, so a later hold wins on the bones both name (the
        # gunner's arms from Lind's idle, at the lengths Lind's clips give them in every other
        # state, then her fingers from the loader's).
        for up in (part["upper"] if isinstance(part.get("upper"), list) else [part["upper"]] if "upper" in part else []):
            # "of" borrows another member's clip (the crew share one rig): the gunner holds the
            # barrel with the loader's arms from the loader's idle.
            up_action = action_for(members[up["of"]] if "of" in up else arm, up["clip"])
            if up_action is None:
                raise SystemExit(f"{name}: no clip {up['clip']} on {member}")
            tops = up.get("from", "Spine1_M")
            names = set().union(*(subtree(arm, t) for t in ([tops] if isinstance(tops, str) else tops)))
            uppers.setdefault(member, []).append((pose_at(arm, up_action, up["frame"]), names))
        if state.get("idle_hair") and member in donor:
            # A donor clip leaves her hair in its bind pose, where the fringe cuts into her face.
            # Her own idle lifts it clear, so her hair chains hold its pose at frame 1. A member
            # on her own clip keeps its hair.
            idle = action_for(arm, spec["formation_clip"][member])
            chains = set().union(*(subtree(arm, b.name) for b in arm.data.bones["Head_M"].children if b.name.startswith("Hair_")))
            hair[member] = (pose_at(arm, idle, 1), chains)
        first, last = clip_span(action, part)
        if pingpong is not None:
            play_pingpong(arm, action, first, first + pingpong)
            continue
        clip_len = int(last - first)
        offset = int(part.get("offset", 0))
        start = 1 - offset if loop else 1 + offset
        strip = play(arm, action, start, loop)
        strip.action_frame_start, strip.action_frame_end = first, last
        strip.frame_end = strip.frame_start + (last - first) * strip.repeat
        length = max(length, clip_len + 1 if loop else clip_len + 1 + offset)
    if "length" in state:
        length = state["length"]
    if pingpong is not None:
        length = 2 * pingpong + 1
    elif "length_from" in state:
        # A state that is one member's action (the gunner's shot) lasts as long as her clip.
        part = state["crew"][state["length_from"]]
        first, last = clip_span(action_for(members[state["length_from"]], part["clip"]), part)
        length = int(last - first) + 1 + int(part.get("offset", 0))
    if first_only:
        length = 1
    for prop, how in state["props"].items():
        obj = props[prop]
        reset(obj)
        if how == "idle":
            obj.matrix_parent_inverse, obj.matrix_basis = (m.copy() for m in prop_base[prop])
            idle = action_for(obj, spec["prop_idle"][prop])
            if pingpong is not None:
                # In step with its carrier's idle, which ping-pongs from its first frame too.
                play_pingpong(obj, idle, idle.frame_range[0], idle.frame_range[0] + pingpong)
            else:
                play(obj, idle, 1, True)
        else:
            reset(obj)
    scene.frame_start, scene.frame_end = 1, length
    motion.animation_data_clear()
    motion.location = (0, 0, 0)

    # The crew bake first and are put in place (formation, travel). The props bake last, so a
    # carried prop follows its carrier where she finally stands.
    bake(list(members.values()), length, {"POSE"})

    moved = {}
    anchor = None
    if "anchor" in state:
        a = state["anchor"]
        anchor = tracks[("anchor", a["prop"], a["ref"], a.get("frame", 1))]
    for mname, arm in members.items():
        part = state["crew"].get(mname, {})
        moved[mname] = place(arm, mname, part.get("place", default_place), state.get("in_place"), part, anchor)
        swing = sway_angles(arm, part["sway"], length) if "sway" in part else None
        if mname in uppers:
            for held in uppers[mname]:
                hold_bones(arm, *held)
        if swing is not None:
            apply_sway(arm, part["sway"], swing, length)
        if "raise" in part:
            raise_arms(arm, part["raise"], length)
        if "open" in part:
            open_elbows(arm, part["open"], length)
        if "spine_twist" in part:
            tw_deg = float(part["spine_twist"])
            up_a = arm.matrix_world.inverted().to_3x3() @ Vector((0.0, 0.0, 1.0))
            up_a.normalize()
            sp_bones = ("Spine1_M", "Spine2_M", "Chest_M")
            q_sp = Quaternion(up_a, math.radians(tw_deg) / len(sp_bones))
            q_hd = Quaternion(up_a, -math.radians(tw_deg) / 2.0)
            q_sr = Quaternion(up_a, -math.radians(tw_deg))
            keep_aim = part.get("keep_aim", True)
            for f in range(1, length + 1):
                scene.frame_set(f)
                for bn in sp_bones:
                    turn_about(arm.pose.bones[bn], q_sp, arm.pose.bones[bn].head.copy())
                    key_pose(arm.pose.bones[bn], f)
                if keep_aim:
                    for bn in ("Neck_M", "Head_M"):
                        turn_about(arm.pose.bones[bn], q_hd, arm.pose.bones[bn].head.copy())
                        key_pose(arm.pose.bones[bn], f)
                    if "Shoulder_R" in arm.pose.bones:
                        turn_about(arm.pose.bones["Shoulder_R"], q_sr, arm.pose.bones["Shoulder_R"].head.copy())
                        key_pose(arm.pose.bones["Shoulder_R"], f)
        if mname in hair:
            hold_bones(arm, *hair[mname])
        if "breathe" in part:
            breathe(arm, mname, part["breathe"])


    if "travel" in state:
        lead = members[state["travel"]]
        pts = []
        for f in range(1, length + 1):
            scene.frame_set(f)
            pts.append(ground((lead.matrix_world @ lead.pose.bones["Root_M"].matrix).translation))
        to_root = root.matrix_world.inverted().to_3x3()
        for f, p in enumerate(pts, start=1):
            delta = p - pts[0]
            key_location(motion, None, f, to_root @ delta)
            for mname, arm in members.items():
                bone = arm.data.bones["root"]
                back = bone.matrix_local.to_3x3().inverted() @ (arm.matrix_world.inverted().to_3x3() @ -delta)
                key_location(arm, "root", f, places[mname][0] + back)
        print(f"{name}: travel {pts[-1] - pts[0]} over {length} frames from {state['travel']}")

    for mname in sorted(donor):
        if "lower_knees" in state:
            lower_knees(members[mname], float(state["lower_knees"]), length)
        swing_coat(members[mname], length)
        print(f"{name}: coat follows the thighs on {mname}")

    for prop, how in state["props"].items():
        obj = props[prop]
        if how == "idle":
            continue
        if "follow" in how:
            follow(obj, how, moved[how["follow"]], length)
        elif "match" in how:
            match(obj, prop, how)
            if "grips_ref" in how:
                # The prop rides the matched bone, so by default only the other hands reach for
                # it: a hand reaching for a prop that rides its own wrist chases itself.
                g = how["grips_ref"]
                held = how.get("bone", "Wrist_R")
                grips = ref_grips(g, g.get("sides", tuple(s for s in ("L", "R") if held != f"Wrist_{s}")))
                bpy.context.view_layer.update()
                miss = hold(members[how["carrier"]], obj, grips, length)
                print(f"{name}: {how['carrier']} grips {prop}, worst miss " + ", ".join(f"{k} {v:.3f}" for k, v in sorted(miss.items())))
        elif "ground" in how:
            on_ground(obj, how)
        else:
            if "idle_pose" in how:
                basis = pose_at(obj, action_for(obj, spec["prop_idle"][prop]), 1)
                how["_idle_pose"] = {b: basis[b] for b in how["idle_pose"]}
                reset(obj)
            grips = sling(obj, prop, how)
            if grips:
                bpy.context.view_layer.update()
                miss = hold(members[how["carrier"]], obj, grips, length)
                print(f"{name}: {how['carrier']} holds {prop}, worst miss " + ", ".join(f"{k} {v:.3f}" for k, v in sorted(miss.items())))
        carry_bones(obj, how, length)
    # Props bake object and pose together: their armatures sit at scale 1 under the team root,
    # so the object bake is sound for them, and a held prop's placement varies by state.
    bake(list(props.values()), length, {"POSE", "OBJECT"})

    if spec.get("preview") or first_only:
        preview(name, length)
    keep(name, length)
    if not first_only:
        export(name, length)


def keep(name, length):
    """Hold on to a state's baked actions: the review file plays them, and a transition reads
    the poses its states meet it on."""
    held = {}
    for o in list(members.values()) + list(props.values()) + [motion]:
        act = o.animation_data.action if o.animation_data else None
        if act is not None:
            act = act.copy()
            act.name = f"{o.name}|{name}"
            act.use_fake_user = True
        held[o.name] = act
    baked[name] = (length, held)
    if spec.get("review"):
        review.append((name, length, held))


def export(name, length):
    # The exporter takes the channels a take leaves unkeyed from the pose the scene stands in, so
    # every state is exported from its last frame, with or without the preview renders (which
    # leave the scene there too).
    scene.frame_set(length)
    with_meshes = name == "Idle"
    bpy.ops.object.select_all(action="DESELECT")
    for o in bpy.data.objects:
        if o.type in ({"ARMATURE", "EMPTY", "MESH"} if with_meshes else {"ARMATURE", "EMPTY"}):
            o.select_set(True)
    path = f"{out_dir}/{team}_default.fbx" if with_meshes else f"{out_dir}/{team}_{name.lower()}.fbx"
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, add_leaf_bones=False, bake_anim=True,
                             bake_anim_use_all_bones=True, bake_anim_use_nla_strips=False,
                             bake_anim_use_all_actions=False, bake_anim_force_startend_keying=True,
                             # Unsimplified: a prop held still (the launcher in the deployed
                             # stance) has constant curves, which simplification drops, and the
                             # prop then falls back to its rest spot on the ground.
                             bake_anim_simplify_factor=0.0,
                             object_types={"ARMATURE", "MESH", "EMPTY"}, path_mode="STRIP", embed_textures=False)
    print(f"wrote {path}: {length} frames")


def ease(t, window):
    """How far through <window> (a start and an end, shares of the take) <t> is, eased in and
    out: 0 before it, 1 after it. The ease is cubic unless ANAT["easing"] (the member's or the
    prop's "easing") asks for "quintic" (minimum jerk, with no jump in acceleration at either end)
    or "gentle" (a blend of the two, a little over half cubic)."""
    a, b = window
    if t <= a:
        return 0.0
    if t >= b:
        return 1.0
    s = (t - a) / (b - a)
    mode = ANAT.get("easing")
    if mode == "gentle":
        c = s * s * (3.0 - 2.0 * s)
        q = s * s * s * (s * (s * 6.0 - 15.0) + 10.0)
        return 0.55 * c + 0.45 * q
    if mode == "quintic":
        return s * s * s * (s * (s * 6.0 - 15.0) + 10.0)
    return s * s * (3.0 - 2.0 * s)


def _qlog(q):
    """Shortest-arc rotation vector (axis * angle) for a unit quaternion."""
    qn = q.normalized()
    if qn.w < 0.0:
        qn = -qn
    ax, ang = qn.to_axis_angle()
    return ax * ang if ang > 1e-8 else Vector((0.0, 0.0, 0.0))


def _qexp(v):
    """Unit quaternion from a rotation vector (axis * angle)."""
    ang = v.length
    return Quaternion(v / ang, ang) if ang > 1e-8 else Quaternion()


def step_spring_quat(cur, vel, target, f_hz, zeta, dt):
    """Advance an unconditionally stable implicit second-order quaternion spring-damper by <dt>."""
    if cur is None:
        return target.copy(), Vector((0.0, 0.0, 0.0))
    tgt = target if cur.dot(target) >= 0.0 else -target
    err = _qlog(cur.inverted() @ tgt)
    w = 2.0 * math.pi * float(f_hz)
    denom = 1.0 + 2.0 * float(zeta) * w * dt + w * w * dt * dt
    vel = (vel + err * (w * w * dt)) / denom
    cur = (cur @ _qexp(vel * dt)).normalized()
    return cur, vel


def cardinal_ride(knots, t, tension=0.45):
    """Evaluate a C1-continuous Cardinal spline through prop ride knots [(t_k, loc_k, quat_k, hold_k)]
    in carrier-bone space. Every knot is hit exactly and holds keep zero tangent so there is no drift."""
    if t <= knots[0][0]:
        return knots[0][1].copy(), knots[0][2].copy()
    if t >= knots[-1][0]:
        return knots[-1][1].copy(), knots[-1][2].copy()
    qs = [knots[0][2].copy()]
    for _, _, qk, _ in knots[1:]:
        q = qk.copy()
        q.make_compatible(qs[-1])
        qs.append(q)
    n = len(knots)
    k = 0
    while k < n - 2 and t > knots[k + 1][0]:
        k += 1
    t0, l0, _, h0 = knots[k]
    t1, l1, _, h1 = knots[k + 1]
    q0, q1 = qs[k], qs[k + 1]
    dt = t1 - t0
    if dt <= 1e-9 or ((l1 - l0).length < 1e-7 and q0.rotation_difference(q1).angle < 1e-6):
        return l1.copy(), q1.copy()
    u = max(0.0, min(1.0, (t - t0) / dt))
    scale = 1.0 - max(0.0, min(1.0, float(tension)))

    def loc_tan(j):
        if j <= 0 or j >= n - 1 or knots[j][3]:
            return Vector((0.0, 0.0, 0.0))
        d_prev = knots[j][1] - knots[j - 1][1]
        d_next = knots[j + 1][1] - knots[j][1]
        if d_prev.length < 1e-6 or d_next.length < 1e-6:
            return Vector((0.0, 0.0, 0.0))
        span_t = knots[j + 1][0] - knots[j - 1][0]
        m = (knots[j + 1][1] - knots[j - 1][1]) * (scale / max(span_t, 1e-6))
        if d_prev.dot(d_next) < 0.0:
            m *= 0.35
        return m

    def ang_tan(j):
        if j <= 0 or j >= n - 1 or knots[j][3]:
            return Vector((0.0, 0.0, 0.0))
        v_prev = _qlog(qs[j - 1].inverted() @ qs[j])
        v_next = _qlog(qs[j].inverted() @ qs[j + 1])
        if v_prev.length < 1e-6 or v_next.length < 1e-6:
            return Vector((0.0, 0.0, 0.0))
        span_t = knots[j + 1][0] - knots[j - 1][0]
        m = (v_prev + v_next) * (scale / max(span_t, 1e-6))
        if v_prev.dot(v_next) < 0.0:
            m *= 0.35
        return m

    u2, u3 = u * u, u * u * u
    h00 = 2.0 * u3 - 3.0 * u2 + 1.0
    h10 = u3 - 2.0 * u2 + u
    h01 = -2.0 * u3 + 3.0 * u2
    h11 = u3 - u2
    loc = l0 * h00 + loc_tan(k) * (dt * h10) + l1 * h01 + loc_tan(k + 1) * (dt * h11)
    d1 = _qlog(q0.inverted() @ q1)
    w0 = ang_tan(k) * dt
    w1 = ang_tan(k + 1) * dt
    if w1.length > 1e-7:
        w1 = (q0.inverted() @ q1).to_matrix() @ w1
    rot_vec = w0 * h10 + d1 * h01 + w1 * h11
    quat = (q0 @ _qexp(rot_vec)).normalized()
    return loc, quat


def smooth_action_quats(arm, length, bone_weights, sigma=1.2, radius=3):
    """Apply a zero-phase Gaussian quaternion SLERP filter over baked action curves for <bone_weights>
    ({bone_name: [w_1..w_length]}). Endpoints and zero-weight frames are untouched."""
    act = arm.animation_data.action if arm.animation_data else None
    if act is None or length < 5:
        return
    r = max(1, int(radius))
    sig = max(0.3, float(sigma))
    kern = [math.exp(-0.5 * (off / sig) ** 2) for off in range(-r, r + 1)]
    ksum = sum(kern)
    kern = [w / ksum for w in kern]
    by_bone = {}
    for fc in fcurves(act):
        if fc.data_path.startswith('pose.bones["') and fc.data_path.endswith('"].rotation_quaternion'):
            bn = fc.data_path[len('pose.bones["'):-len('"].rotation_quaternion')]
            by_bone.setdefault(bn, [None] * 4)[fc.array_index] = fc
    for bn, weights in bone_weights.items():
        fcs = by_bone.get(bn)
        if fcs is None or not all(fcs):
            continue
        qs = [Quaternion([fc.evaluate(f) for fc in fcs]).normalized() for f in range(1, length + 1)]
        for idx in range(1, length):
            qs[idx].make_compatible(qs[idx - 1])
        out = [qs[0]]
        for idx in range(1, length - 1):
            wf = weights[idx]
            if wf <= 1e-4:
                out.append(qs[idx])
                continue
            q0 = qs[idx]
            acc = Vector((0.0, 0.0, 0.0))
            for off, kw in zip(range(-r, r + 1), kern):
                j = max(0, min(length - 1, idx + off))
                acc += _qlog(q0.inverted() @ qs[j]) * kw
            q_sm = (q0 @ _qexp(acc)).normalized()
            out.append(q0.slerp(q_sm, wf))
        out.append(qs[-1])
        for idx in range(1, length):
            out[idx].make_compatible(out[idx - 1])
        for ci, fc in enumerate(fcs):
            for kp in fc.keyframe_points:
                fi = int(round(kp.co.x)) - 1
                if 0 <= fi < length:
                    kp.co.y = out[fi][ci]
            fc.update()


def mix(m0, m1, s):
    """A placement <s> of the way from <m0> to <m1>: location and scale in a line, turn by slerp.
    A bone shrunk to nothing (a hidden round) has no turn to slerp, so it keeps its own end's
    placement and grows or vanishes at the end of the way."""
    l0, r0, k0 = m0.decompose()
    l1, r1, k1 = m1.decompose()
    if min(k0) < 1e-4 or min(k1) < 1e-4:
        return m1.copy() if s >= 1.0 else m0.copy()
    r1.make_compatible(r0)
    return Matrix.LocRotScale(l0.lerp(l1, s), r0.slerp(r1, s), k0.lerp(k1, s))


def sample(name, end):
    """Every crew member's and prop's pose at a built state's last frame (<end> True or "end"),
    its first (False), or a frame of it (a number): bone bases, armature-space bone placements,
    world bone placements and the object's own."""
    length, held = baked[name]
    objs = list(members.values()) + list(props.values())
    for o in objs:
        assign(reset(o), held[o.name])
    scene.frame_set(length if end is True or end == "end" else 1 if end is False else max(1, min(length, int(end))))
    out = {}
    for o in objs:
        out[o.name] = {
            "basis": {pb.name: pb.matrix_basis.copy() for pb in o.pose.bones},
            "pose": {pb.name: pb.matrix.copy() for pb in o.pose.bones},
            "world": {pb.name: o.matrix_world @ pb.matrix for pb in o.pose.bones},
            "object": o.matrix_world.copy(),
        }
    for o in objs:
        o.animation_data.action = None
    return out


def basis_of(pb, pose, parent_pose):
    """The basis that puts a pose bone at <pose> (armature space) under its parent at
    <parent_pose>."""
    b = pb.bone
    if b.parent is None:
        return b.matrix_local.inverted() @ pose
    rest = b.parent.matrix_local.inverted() @ b.matrix_local
    return rest.inverted() @ parent_pose.inverted_safe() @ pose


def key_basis(pb, m, frame, hidden=False):
    """Key a pose bone's basis, shrunk to a thousandth if <hidden>: a bone at no scale makes its
    matrix singular for the visual bake."""
    loc, rot, scl = m.decompose()
    pb.location, pb.rotation_quaternion, pb.scale = loc, rot, Vector((0.001, 0.001, 0.001)) if hidden else scl
    pb.keyframe_insert("location", frame=frame)
    pb.keyframe_insert("rotation_quaternion", frame=frame)
    pb.keyframe_insert("scale", frame=frame)


def build_transition(state):
    """A take that carries the team from one state's last frame to the next state's first
    ("between"), where a cross-fade would slide the crew and fly the props. The way back plays it
    reversed. Both states, and any state a key pose names, are built first in the same run.

    A crew member goes through her "keys" in turn, each a pose at a share of the take ("at"):
    "from" (the first state's last frame), "to" (the second state's first) or [<state>, <frame>]
    (1, or "end" for its last). A key can turn her about her feet ("turn", degrees, positive
    anticlockwise seen from above), move her across the ground ("shift", metres in the team's
    frame, clear of a crewmate who stands where the pose would put her). "of" takes a crewmate's
    pose instead, where she stands in it: the crew share one rig, and a member with no crouch of
    her own borrows one. Between keys her bones
    turn from the one pose to the other and her feet step the ground between, in as many steps
    as strides of "stride" metres cover it, the farther foot first and the two in turn, each
    lifted "lift" metres and planted between steps by leg IK. Her body goes as far between the
    keys as her two feet have on average, so it never runs ahead of a planted foot, and her hips
    sink "crouch" metres (0.05) at the middle of a stretch she steps, so legs straight at both
    keys have the reach to stay planted. "steps" sets how many steps each foot takes outright. A
    foot with less than "still" metres to go is not stepped, and a key's own "steps" counts the
    steps that bring her to it. "coat" turns her coat's chains with how far the IK moved her
    thighs off the blended pose (follow_thighs). "move": [<start>, <end>] is short for keys from
    the one end to the other.

    "walks" ([{"from", "to", "steps"}], each from a key to a key) walks her a planned path
    instead. Her shape blends from the one key's pose to the other's over the walk's last part
    (from "settle", 0.6, of the way), her hips go a straight line at a speed that rises over the
    first "accel" share and falls over the last (0.3), and she turns to face the way she goes
    over the first "turn_in" share and to the end key's facing over the "turn_out" share (0.35
    each) that ends at "turn_end" (1.0), so the turns overlap the walking ("face": false keeps
    her facing her own way, for back steps). A walk that ends in a kneel finishes turning before
    she goes down ("turn_end" before 1, "settle" after the turn), so the knees do not follow a
    turning body over feet already set for the kneel. "steps" footfalls land along that path in
    turn, half a step's share of her journey (hips' travel and turning, "turn" metres a radian,
    0.25) before the first and whole steps after, off the foot on the side she turns to ("lead"
    to choose), each beside where her hips will be in the middle of that foot's time alone on
    the ground, so she passes over it, but never past where her hips stop nor more than "stride"
    metres (0.42) ahead of the other foot, and turned as she will have turned then, the last two
    on the end key's feet, the very last a short closing step ("closing" share of its step, 0.6)
    that lands as she starts to settle, the first in the air for "first" of its step (0.8, less
    so her weight moves over the other foot before it lifts), and a swinging foot bows out
    "track" metres (0.04) to pass beside the planted one. Their timing varies by "vary" (0.1 of
    a step, the same each bake). A foot rolls up on its toes before it lifts, eases off the
    ground, swings "lift" metres up (0.06), comes down softly from toes pointing down to toes
    up, and rolls down off its heel ("roll", degrees: [25, 15]). Her pelvis turns with the
    stride (the forward foot's hip forward, up to 10 degrees) and her spine turns back, so her
    chest stays steady and her legs reach further. The last two footfalls land flat on the end
    key's feet. The standing leg stays straight: her hips sit at the height it reaches, rising
    over the standing foot and falling as her feet part, and only the swinging leg bends (not in
    the settle). A walking knee hinges over the way its foot points more than the way her hips
    face, and follows the pose's own knee only as she settles into the end pose (knee_aim). A
    planted foot pivots on its ball once her body has turned more than "pivot" degrees (20) from
    the way it was set down facing, so turns need no steps of their own. A foot leaves the
    ground at least 4 frames from any crewmate's walk lift (its swing takes a little more or
    less of the step), so the crew never step off together. Some options change a walk only
    where they are set: "stride_speed" (an exponent, 0.45 for a walk) spaces her footfalls so a
    step's length grows with her speed as that power, short steps setting off and stopping, long
    ones at cruise, "sway" (metres) carries her hips across over the foot bearing her weight, and
    "toe_out" (degrees) points the feet she walks on along her heading, turned out that far,
    instead of at the start pose's own angle.

    "bend" turns her spine "degrees" forward from the waist over its "window" (the gunner
    bending to set the barrel down). "look" turns her neck and head towards where the second
    state has a prop's bone ("at", up to "limit" degrees, about the vertical only with "level").
    "grab" puts her hands on points of a placed prop ("hands": {<side>: [<bone>, <share>]}, a
    share of the way from the bone's head to the part's far end) over its "window", after the
    props are placed, so they follow the prop (the loader's hands on the bipod's legs as they
    open). A window of two shares rises and settles again, and of four rises, holds and falls. A
    grab's hands close round the parts (wrap_hand) with the elbows down and out, so the forearms
    come to the part from outside it.

    "twist" turns her spine "degrees" about the vertical ("side" 1 anticlockwise seen from
    above, -1 clockwise, or else whichever way is towards where the second state has a prop's
    bone ("toward"): over a "window" of two shares it rises and settles again, and of four it
    rises over the first two, holds, and turns back over the last two. "hands" keeps her hands
    on a prop's bone as the first state holds it ("prop", "bone") until "until" and lets go by
    "release": the prop moves by its own rule and her arms follow it. "fingers": "from" keeps
    the fingers of a holding hand closed as the first state has them, on a grab too. "sides" can
    give each hand its own [<until>, <release>] (the gunner's left hand letting go as her torso
    turns back). "slide" (a window) moves both grips along the part's long axis towards the
    stretch nearest her shoulders, so hands set where a carry held a barrel still reach it on
    its plate, and "wrap" (a window) closes each hand round the part there instead of keeping
    the carry's hand angle (wrap_hand), so the wrist stays in line with the forearm as the
    barrel turns.

    A prop's rule: with a "carrier" it rides one of her bones ("bone", Chest_M by default) and
    changes its hold on her over its "window", or with "lands" goes from where she holds it to
    where the second state has it. With no carrier it goes straight from the one placement to
    the other. "phases" runs rules in turn, each until its "until" (the last for the rest of the
    take): "place" "from" or "to" holds it at either end's placement, "hide" shrinks it away,
    a "carrier" with "ride"
    ({at, rot}) puts it on her bone at a placement of its own, blended in over "blend" (a rifle
    slung on her back), and "clear" ({"of": <member>, "by": <metres>}) pushes a landing part out
    flat from her torso until its long axis keeps that far from her spine, faded in over "fade"
    and out as it lands.
    A "path" of [<share of the take>, <share of the way>] points stands in for the "window" and
    takes the prop along its way in stages (the barrel lowered and held, then set on its plate).
    "opens" goes from where the phase before would hold it to where the second state has it,
    over its own span (the bipod's legs swinging open as she sets it down), and a "carrier"
    holds it on her bone as it was when the phase began. With "upright" the part goes whole in
    its first state's shape, its own bone's head on her bone ("lift" metres up), turned as the
    second state stands it (the folded bipod upright in the loader's hand). "hide_between" shows
    it only on the first and last frames, each at its own end. "bones" gives a bone of the prop
    (and the bones under it) a rule of its own."""
    ANAT["on"] = False
    name, length = state["name"], int(state["length"])
    first, second = state["between"]
    for needed in (first, second):
        if needed not in baked:
            raise SystemExit(f"{name}: build {needed} before it in the same run")
    a, b = sample(first, True), sample(second, False)
    extra = {}
    for mname, part in state.get("crew", {}).items():
        grabs_ = part.get("grab") or []
        sources = [(key.get("pose", "from"), key.get("arms")) for key in part.get("keys", [])]
        sources += [(g.get("fingers"),) for g in (grabs_ if isinstance(grabs_, list) else [grabs_])]
        if part.get("anatomy") and ("keep_turn" in (part.get("hands") or {}) or any(
                k in g for g in (grabs_ if isinstance(grabs_, list) else [grabs_]) for k in ("keep_turn", "wrist_limit"))):
            # An anatomical hand turns within the forearm's and wrist's own ranges (anat_hand),
            # which keeps no way round from frame to frame and reads no wrist limit.
            raise SystemExit(f"{name}: {mname} has anatomy, whose hands take no keep_turn or wrist_limit")
        for found in sources:
            for src in found:
                if isinstance(src, list) and tuple(src) not in extra:
                    if src[0] not in baked:
                        raise SystemExit(f"{name}: build {src[0]} before it in the same run")
                    extra[tuple(src)] = sample(src[0], src[1])
    for o in list(members.values()) + list(props.values()):
        ad = reset(o)
        ad.action = bpy.data.actions.new(f"{o.name}|{name}|bake")
    motion.animation_data_clear()
    motion.location = (0, 0, 0)
    scene.frame_start, scene.frame_end = 1, length
    span = max(1, length - 1)
    ends = {"from": a, "to": b}

    def rule_for(pname, bone):
        """A prop bone's rule, and the bone that owns it (itself or the nearest bone above it
        with a rule of its own)."""
        how = state.get("props", {}).get(pname, {})
        node = props[pname].data.bones[bone]
        while node is not None:
            if node.name in how.get("bones", {}):
                return how["bones"][node.name], node.name
            node = node.parent
        return how, None

    def carried(pname, bone, rule, t):
        """A prop bone's world placement under a rule that keeps no state."""
        w0, w1 = a[pname]["world"][bone], b[pname]["world"][bone]
        s = along(rule["path"], t) if "path" in rule else ease(t, rule.get("window", (0.0, 1.0)))
        if "carrier" not in rule:
            return mix(w0, w1, s)
        carrier = members[rule["carrier"]]
        cb = rule.get("bone", transition_carry_bone)
        c_now = carrier.matrix_world @ carrier.pose.bones[cb].matrix
        c0 = carrier.matrix_world @ a[carrier.name]["pose"][cb]
        c1 = carrier.matrix_world @ b[carrier.name]["pose"][cb]
        if rule.get("lands"):
            world = mix(c_now @ c0.inverted() @ w0, w1, s)
            if "clear" in rule:
                world = Matrix.Translation(clearance(pname, bone, world, rule["clear"], t, s)) @ world
            return world
        return c_now @ mix(c0.inverted() @ w0, c1.inverted() @ w1, s)

    axes = {}

    def clearance(pname, bone, world, clear, t, s):
        """How far to push a carried part out from a crew member's torso, flat across the ground:
        enough that its long axis keeps "by" metres from her spine (hips to neck), faded in over
        "fade" and out as the part reaches the second state's placement, so neither end moves.
        A barrel lowered across her chest otherwise leaves her hands nowhere to close on it but
        inside her body."""
        if (pname, bone) not in axes:
            axes[pname, bone] = part_axis(props[pname], bone)
        axis, lo, hi, base, radius = axes[pname, bone]
        who = members[clear["of"]]
        spine0 = who.matrix_world @ who.pose.bones["Spine1_M"].head
        spine1 = who.matrix_world @ who.pose.bones["Neck_M"].head
        a, b_ = world @ (base + axis * lo), world @ (base + axis * hi)
        best = None
        for i in range(21):
            x = a.lerp(b_, i / 20)
            d = spine1 - spine0
            on = spine0.lerp(spine1, max(0.0, min(1.0, (x - spine0).dot(d) / d.length_squared)))
            gap = x - on
            if best is None or gap.length < best.length:
                best = gap
        flat = Vector((best.x, best.y, 0.0))
        short = float(clear["by"]) - best.length
        if short <= 0.0 or flat.length < 1e-6:
            return Vector()
        weight = ease(t, clear.get("fade", (0.0, 0.1))) * (1.0 - s)
        return flat.normalized() * short * weight

    def up_of(arm):
        return (arm.matrix_world.inverted().to_3x3() @ Vector((0.0, 0.0, 1.0))).normalized()

    def plan_steps(f0, f1, metres, window, part):
        """Each step a slot of the window, overlapping its neighbours by "overlap", the feet
        taking the slots in turn, the farther foot first. "steps" sets how many steps each foot
        takes, or else there are as many as strides of "stride" metres cover. A foot's steps each
        cover an equal share of its way."""
        feet = {s: (f1[s].translation - f0[s].translation).length * metres for s in ("L", "R")}
        stepping = sorted((s for s in ("L", "R") if feet[s] > float(part.get("still", 0.03))),
                          key=lambda s: -feet[s])
        w0, w1 = window
        steps = {}
        if not stepping:
            return steps
        if "steps" in part:
            n = len(stepping) * max(1, int(part["steps"]))
        else:
            n = max(len(stepping), math.ceil(feet[stepping[0]] / float(part.get("stride", 0.5))))
            if len(stepping) == 2 and n % 2:
                n += 1
        d = (w1 - w0) / n
        # "overlap" (a share of a slot, a quarter by default) lets one foot lift before the other
        # lands. At 0 one leg moves at a time.
        over = d * float(part.get("overlap", 0.25))
        order = [stepping[i % len(stepping)] for i in range(n)]
        count = {s: order.count(s) for s in stepping}
        fracs = {s: [(j + 1) / count[s] for j in range(count[s])] for s in stepping}
        for s in stepping:
            slots = [i for i, o in enumerate(order) if o == s]
            prev = 0.0
            steps[s] = []
            for i, f in zip(slots, fracs[s]):
                steps[s].append(((max(w0, w0 + i * d - over), min(w1, w0 + (i + 1) * d + over)), prev, f))
                prev = f
        return steps

    def stride(hops, t):
        """How far along its way a stepping foot is at <t>, and how high it is lifted."""
        done, raised = 0.0, 0.0
        for win, f0, f1 in hops:
            if t >= win[0]:
                g = ease(t, win)
                done, raised = f0 + (f1 - f0) * g, math.sin(math.pi * g)
        return done, raised

    def key_bases(mname, arm, key):
        """A key's bone bases and its ankles' armature-space placements."""
        src = key.get("pose", "from")
        # "of" borrows a crewmate's pose (the crew share one rig), standing where she stands.
        bases = (ends[src] if isinstance(src, str) else extra[tuple(src)])[key.get("of", mname)]["basis"]
        for pb in arm.pose.bones:
            pb.matrix_basis = bases[pb.name].copy()
        if key.get("arms"):
            # Opt-in: her arms and hands (from the scapulas out) as another pose has them, the
            # rest of her as "pose" has it: a two-handed hold on a straight standing body. The
            # arms keep their turn from the chest, so a prop held as that pose holds it stays
            # in both hands.
            asrc = key["arms"]
            arms_from = (ends[asrc] if isinstance(asrc, str) else extra[tuple(asrc)])[key.get("arms_of", key.get("of", mname))]["basis"]
            seen = None
            if key.get("arms_frame") == "hips":
                # The arms turned as that pose turns them seen from her hips, not her chest: a
                # hold made on a body leaning forward keeps its angle on a body standing straight.
                for pb in arm.pose.bones:
                    pb.matrix_basis = arms_from[pb.name].copy()
                bpy.context.view_layer.update()
                hips_then = arm.pose.bones["Root_M"].matrix.copy()
                seen = {sd: hips_then.inverted() @ arm.pose.bones[f"Scapula_{sd}"].matrix for sd in ("L", "R")}
                for pb in arm.pose.bones:
                    pb.matrix_basis = bases[pb.name].copy()
            amix = float(key.get("arms_mix", 1.0))
            for pb in arm.pose.bones:
                if is_arm_bone(pb.name):
                    pb.matrix_basis = (mix(pb.matrix_basis, arms_from[pb.name], amix)
                                       if amix < 0.999 else arms_from[pb.name].copy())
            if seen is not None:
                bpy.context.view_layer.update()
                hips_now = arm.pose.bones["Root_M"].matrix
                for sd in ("L", "R"):
                    scapula = arm.pose.bones[f"Scapula_{sd}"]
                    turned = (hips_now @ seen[sd]).to_quaternion()
                    if amix < 0.999:
                        now_sc = scapula.matrix.to_quaternion()
                        turned.make_compatible(now_sc)
                        turned = now_sc.slerp(turned, amix)
                    scapula.matrix = Matrix.LocRotScale(scapula.matrix.translation, turned, scapula.matrix.to_scale())
                    bpy.context.view_layer.update()
        for sd, deg in key.get("elbows", {}).items():
            # Opt-in "elbows" {<side>: degrees}: the elbow bent that much more, so a relaxed arm
            # keeps a little bend rather than hanging locked.
            bend_elbow(arm, sd, float(deg))
        bpy.context.view_layer.update()
        root_pb = arm.pose.bones["root"]
        if key.get("turn"):
            turn_about(root_pb, Quaternion(up_of(arm), math.radians(float(key["turn"]))), root_pb.head.copy())
        if key.get("shift"):
            move = arm.matrix_world.inverted().to_3x3() @ Vector((float(key["shift"][0]), float(key["shift"][1]), 0.0))
            root_pb.matrix = Matrix.Translation(move) @ root_pb.matrix
            bpy.context.view_layer.update()
        bpy.context.view_layer.update()
        ankles = {s: arm.pose.bones[f"Ankle_{s}"].matrix.copy() for s in ("L", "R")}
        flat_ankles = {s: ankles[s].copy() for s in ("L", "R")}
        if key.get("feet") or key.get("heel") or key.get("lower") or key.get("toe"):
            # Opt-in, a pose no clip has (a lunge onto one knee): "feet" moves a foot's
            # placement [forward, left] metres in her facing, "heel" raises a heel by degrees
            # about its toes, and "lower" drops her hips by metres while her feet stay where they
            # are, so the leg IK bends the knees.
            up_a = up_of(arm)
            to_arm = arm.matrix_world.inverted().to_3x3()
            fw = arm.matrix_world.to_3x3() @ facing_of(arm, up_a)
            fw = Vector((fw.x, fw.y, 0.0)).normalized()
            left = Vector((-fw.y, fw.x, 0.0))
            toes = {s: ankles[s].inverted() @ arm.pose.bones[f"Toes_{s}"].head for s in ("L", "R")}
            for s, (ahead, aside) in key.get("feet", {}).items():
                ankles[s] = Matrix.Translation(to_arm @ (fw * float(ahead) + left * float(aside))) @ ankles[s]
            # "toe" {<side>: degrees} points a foot along her facing turned out that far (in, if
            # less than 0), where the pose's own foot is turned too far for the stance.
            up_arm = up_a.normalized()
            fw_arm = (to_arm @ fw).normalized()
            for s, deg in key.get("toe", {}).items():
                here = ankles[s].translation.copy()
                toe_way = ankles[s].to_3x3() @ toes[s]
                toe_way -= up_arm * toe_way.dot(up_arm)
                sgn = 1.0 if s == "L" else -1.0
                want = Quaternion(up_arm, sgn * math.radians(float(deg))) @ fw_arm
                spin = toe_way.normalized().rotation_difference(want.normalized())
                ankles[s] = Matrix.Translation(here) @ spin.to_matrix().to_4x4() @ Matrix.Translation(-here) @ ankles[s]
            flat_ankles = {s: ankles[s].copy() for s in ("L", "R")}
            for s, deg in key.get("heel", {}).items():
                toe = ankles[s] @ toes[s]
                back = ankles[s].translation - toe
                back -= up_a * back.dot(up_a)
                axis = back.normalized().cross(up_a).normalized()
                ankles[s] = (Matrix.Translation(toe) @ Quaternion(axis, math.radians(float(deg))).to_matrix().to_4x4()
                             @ Matrix.Translation(-toe) @ ankles[s])
            if key.get("lower"):
                hips = arm.pose.bones["Root_M"]
                hips.matrix = Matrix.Translation(to_arm @ Vector((0.0, 0.0, -float(key["lower"])))) @ hips.matrix
                bpy.context.view_layer.update()
        return ({pb.name: pb.matrix_basis.copy() for pb in arm.pose.bones}, ankles, flat_ankles)

    # The crew: each bone's basis from key to key, then the legs, the spine and the hands.
    team_lifts = []
    for mname, arm in members.items():
        part = state.get("crew", {}).get(mname, {})
        ANAT["on"] = bool(part.get("anatomy"))
        ANAT["easing"] = part.get("easing")
        keys = part.get("keys") or [{"at": part.get("move", (0.0, 1.0))[0], "pose": "from"},
                                    {"at": part.get("move", (0.0, 1.0))[1], "pose": "to"}]
        poses = [(float(k["at"]),) + key_bases(mname, arm, k) for k in keys]
        metres = arm.matrix_world.to_scale().x
        segments = []
        for (t0, _, f0, _), (t1, _, f1, _), key in zip(poses, poses[1:], keys[1:]):
            if any(w["from"] <= t0 and t1 <= w["to"] for w in part.get("walks", [])):
                segments.append(((t0, t1), {}))
                continue
            # A key's own "steps" counts the steps that bring her to it.
            stretch = dict(part, steps=key["steps"]) if "steps" in key else part
            segments.append(((t0, t1), plan_steps(f0, f1, metres, (t0, t1), stretch)))
        # Lifts of key-to-key steps, so a crewmate's walk keeps clear of them too.
        my_lifts = [win[0] for _, steps in segments for hops in steps.values() for win, _, _ in hops]
        team_lifts.extend(my_lifts)
        up = up_of(arm)
        lift = float(part.get("lift", 0.08))
        crouch = float(part.get("crouch", 0.05)) / metres
        # A leg's reach held a little short of its full length, so the IK keeps its knee's way.
        rest = arm.data.bones
        leg = {sd: 0.998 * ((rest[f"Knee_{sd}"].head_local - rest[f"Hip_{sd}"].head_local).length
                            + (rest[f"Ankle_{sd}"].head_local - rest[f"Knee_{sd}"].head_local).length) for sd in ("L", "R")}

        # Walks: stretches where she walks a planned path of footsteps instead of stepping key
        # to key. The keys at a walk's ends give her pose there. Between them her shape blends
        # from the one to the other over the walk's last part ("settle"), her hips travel a
        # straight line at a speed that rises as she sets off and falls as she arrives, and she
        # turns smoothly to face the way she goes and, towards the end, the way the end key faces,
        # so the turns overlap the walking. Her feet land along that path in turn.
        walks = part.get("walks", [])

        def walk_at(t):
            return next((w for w in walks if w["from"] <= t <= w["to"]), None)

        def segment_at(u):
            i = 0
            while i < len(segments) - 1 and u > segments[i][0][1]:
                i += 1
            return i, ease(u, segments[i][0])

        def flat(v):
            return v - up * v.dot(up)

        walk_body, walk_feet, walk_info = {}, {}, {}
        clip_walks = set()
        for w in walks:
            w0, w1 = float(w["from"]), float(w["to"])
            ends_k = [next((j for j, k in enumerate(keys) if abs(k["at"] - edge) < 1e-6), None) for edge in (w0, w1)]
            if None in ends_k:
                raise SystemExit(f"{name}: {mname}'s walk {w0}-{w1} needs a key at each end")
            b0, b1 = poses[ends_k[0]][1], poses[ends_k[1]][1]
            for pb in arm.pose.bones:
                pb.matrix_basis = b1[pb.name].copy()
            bpy.context.view_layer.update()
            p1, f1_ = flat(arm.pose.bones["Root_M"].head), facing_of(arm, up)
            for pb in arm.pose.bones:
                pb.matrix_basis = b0[pb.name].copy()
            bpy.context.view_layer.update()
            p0, f0_ = flat(arm.pose.bones["Root_M"].head), facing_of(arm, up)
            raw = {sd: arm.pose.bones[f"Ankle_{sd}"].matrix.copy() for sd in ("L", "R")}
            toes = {sd: raw[sd].inverted() @ arm.pose.bones[f"Toes_{sd}"].head for sd in ("L", "R")}
            # From the start key's own feet, as its "feet", "toe" and "heel" left them (the
            # pose's own where it has none), so the walk does not begin with a jump back to them.
            start = {sd: poses[ends_k[0]][2][sd].copy() for sd in ("L", "R")}
            heel = {}
            for sd in ("L", "R"):
                # The heel's pivot: on the floor below the ankle, a little behind it.
                at = arm.matrix_world @ start[sd].translation
                floor = arm.matrix_world.inverted() @ Vector((at.x, at.y, 0.0))
                back = flat(start[sd].translation - start[sd] @ toes[sd])
                heel[sd] = start[sd].inverted() @ (floor + back.normalized() * 0.02 / metres)
            end = {sd: poses[ends_k[1]][2][sd].copy() for sd in ("L", "R")}
            e1, e2 = f0_, up.cross(f0_).normalized()

            def angle_of(v, e1=e1, e2=e2):
                return math.atan2(v.dot(e2), v.dot(e1))

            way = p1 - p0
            th0, th1 = angle_of(f0_), angle_of(f1_)
            faces_way = w.get("face", True) and way.length * metres > 0.05
            thw = angle_of(way) if faces_way else th0
            turn_in, turn_out = wrap_angle(thw - th0), wrap_angle(th1 - thw)
            accel, settle = float(w.get("accel", 0.3)), float(w.get("settle", 0.6))
            into, outof = float(w.get("turn_in", 0.35)), float(w.get("turn_out", 0.35))
            done = float(w.get("turn_end", 1.0))

            if w.get("clip"):
                # Opt-in clip-driven run along the walk's step_path: stitches donor start/loop/stop
                # clips using their own root-motion travel profile along the path so acceleration,
                # bounce, and foot contact follow the native GFL2 run rather than procedural stepping.
                cspec = w["clip"]
                if not cspec.get("step_path"):
                    raise SystemExit(f"{name}: {mname}'s clip walk {w0}-{w1} needs a step_path")
                seq_names = []
                if cspec.get("start"):
                    seq_names.append(cspec["start"])
                for _ in range(int(cspec.get("cycles", 0))):
                    seq_names.append(cspec["loop"])
                if cspec.get("stop"):
                    seq_names.append(cspec["stop"])
                if not seq_names:
                    seq_names.append(cspec["loop"])
                saved_ad = arm.animation_data
                saved_act = saved_ad.action if saved_ad else None
                saved_slot = saved_ad.action_slot if saved_ad else None
                clip_frames, s_cum = [], []
                clip_fwd_dir = None
                cum_base = 0.0
                start_trim = int(cspec["start_frame"]) if cspec.get("start_frame") is not None else None
                for si, cname in enumerate(seq_names):
                    cact = action_for(arm, cname)
                    if cact is None:
                        raise SystemExit(f"{name}: {mname}'s clip walk missing action {cname}")
                    assign(arm.animation_data_create(), cact)
                    cf0, cf1 = int(cact.frame_range[0]), int(cact.frame_range[1])
                    if si == 0 and start_trim is not None:
                        cf0 = max(cf0, min(cf1 - 1, start_trim))
                    # Drop duplicate trailing hold frames (e.g. GFL2 RunStart f25==f24, Run f33==f32)
                    # so stitched clip cycles never inject a 1-frame dead stall mid-run.
                    if cf1 - cf0 >= 2:
                        scene.frame_set(cf1 - 1)
                        h_prev = arm.pose.bones["Root_M"].head.copy()
                        scene.frame_set(cf1)
                        h_last = arm.pose.bones["Root_M"].head.copy()
                        if (h_last - h_prev).length < 1e-5:
                            cf1 -= 1
                    scene.frame_set(cf0)
                    h_start = flat(arm.pose.bones["Root_M"].head)
                    scene.frame_set(cf1)
                    h_end = flat(arm.pose.bones["Root_M"].head)
                    seg_vec = h_end - h_start
                    seg_dir = seg_vec.normalized() if seg_vec.length > 1e-5 else (clip_fwd_dir or facing_of(arm, up))
                    if clip_fwd_dir is None:
                        clip_fwd_dir = seg_dir.copy()
                    seg_dist = max(0.0, seg_vec.dot(seg_dir))
                    for cf in range(cf0 + (1 if si > 0 else 0), cf1 + 1):
                        scene.frame_set(cf)
                        hips_pb = arm.pose.bones["Root_M"]
                        dh = flat(hips_pb.head) - h_start
                        prog = max(0.0, dh.dot(seg_dir))
                        # Zero horizontal travel on Root_M and reset donor root to identity so
                        # root never teleports at cycle boundaries and holds the path cleanly.
                        hips_mat = hips_pb.matrix.copy()
                        arm.pose.bones["root"].matrix_basis = Matrix.Identity(4)
                        bpy.context.view_layer.update()
                        hips_pb.matrix = Matrix.Translation(-dh) @ hips_mat
                        bpy.context.view_layer.update()
                        clip_frames.append({pb.name: pb.matrix_basis.copy() for pb in arm.pose.bones})
                        s_cum.append(cum_base + prog)
                    cum_base += seg_dist
                if saved_ad is not None:
                    saved_ad.action = saved_act
                    if saved_act is not None and saved_slot is not None:
                        saved_ad.action_slot = saved_slot
                s_total = max(1e-6, s_cum[-1])
                clip_fwd_ang = angle_of(clip_fwd_dir)
                keep_names = set()
                # Preserve native hair chains, coat rest (driven later by follow_thighs), and
                # optionally the end key's arms (such as a two-handed rifle hold in Chest_M frame).
                head_b = arm.data.bones.get("Head_M")
                if head_b is not None:
                    keep_names.update(b.name for b in head_b.children_recursive)
                keep_names.update(b.name for b in arm.data.bones if b.name.startswith("Cloth_"))
                if cspec.get("keep_arms", True):
                    keep_names.update(b.name for b in arm.data.bones if is_arm_bone(b.name))
                arm_src = b1 if cspec.get("arms", "to") == "to" else b0
                lk_share = float(cspec.get("lower_knees", 0.0))
                b_in = float(cspec.get("blend_in", 0.08))
                b_out = float(cspec.get("blend_out", 0.10))
                torso_amp = float(cspec.get("torso_amp", 1.0))
                leg_amp = float(cspec.get("leg_amp", 1.0))
                ground_pin = cspec.get("ground_pin")
                # Upright reference pose (start key b0) used when scaling a sprint clip down to
                # an upright tactical jog. Taper back towards 1.0 across any trailing stop clip so
                # the braking finish lands naturally on b1.
                stop_start_idx = len(clip_frames) - 1
                if cspec.get("stop") and len(seq_names) > 1:
                    stop_act = action_for(arm, cspec["stop"])
                    if stop_act is not None:
                        stop_len = int(stop_act.frame_range[1] - stop_act.frame_range[0])
                        stop_start_idx = max(0, len(clip_frames) - 1 - stop_len)
                torso_bones = {"Spine1_M", "Spine2_M", "Chest_M", "Neck_M", "Head_M"}
                leg_bones = {f"{n}_{sd}" for sd in ("L", "R")
                             for n in ("Hip", "HipPart1", "Knee", "KneePart1", "Ankle", "Toes")}
                # A start key that moves her feet ("feet" or "toe") has its legs solved onto them
                # by leg IK, as the stretch before the walk solves them, so blend_in starts on that
                # stretch's own last pose. A start key's "heel" or "lower" is not solved here, and
                # blend_out ends on the end key's bases as they stand.
                for pb in arm.pose.bones:
                    pb.matrix_basis = b0[pb.name].copy()
                bpy.context.view_layer.update()
                if keys[ends_k[0]].get("feet") or keys[ends_k[0]].get("toe"):
                    for sd in ("L", "R"):
                        toes_way, toes_w = toes_lead(arm, sd, start[sd], up)
                        pole = knee_aim(arm, sd, start[sd].translation, metres, {}, toes_way,
                                        pose=1.0, toes_weight=toes_w)
                        reach(arm, sd, start[sd].translation, pole=pole, limb=("Hip", "Knee", "Ankle"))
                        ank_b = arm.pose.bones[f"Ankle_{sd}"]
                        ank_b.matrix = Matrix.LocRotScale(ank_b.matrix.translation, start[sd].to_quaternion(),
                                                          ank_b.matrix.to_scale())
                        bpy.context.view_layer.update()
                        if ANAT["on"]:
                            foot_limits(arm, sd)
                b0_start = {pb.name: pb.matrix_basis.copy() for pb in arm.pose.bones}
                wl_in_wr = None
                wl_in_wr_run = None
                l_finger_bases = {}
                l_finger_run = {}
                arms_level = bool(cspec.get("arms_level", False))
                if cspec.get("lock_left_hand") and not cspec.get("keep_arms", True):
                    for pb in arm.pose.bones:
                        pb.matrix_basis = b1[pb.name].copy()
                    bpy.context.view_layer.update()
                    wl_in_wr = (arm.pose.bones["Wrist_R"].matrix.inverted()
                                @ arm.pose.bones["Wrist_L"].matrix)
                    wl_b = arm.data.bones.get("Wrist_L")
                    if wl_b is not None:
                        l_finger_bases = {b.name: b1[b.name].copy() for b in wl_b.children_recursive}
                    if cspec.get("grip_clip"):
                        # Opt-in: borrow left-hand rifle handguard grip offset and finger curl
                        # from a donor clip (such as Lind's Idle) during the run, easing back to
                        # b1 across RunStop.
                        gact = action_for(arm, cspec["grip_clip"])
                        if gact is not None:
                            g_ad = arm.animation_data
                            g_prev = (g_ad.action, g_ad.action_slot) if g_ad else (None, None)
                            assign(arm.animation_data_create(), gact)
                            scene.frame_set(int(cspec.get("grip_frame", int(gact.frame_range[0]))))
                            bpy.context.view_layer.update()
                            wl_in_wr_run = (arm.pose.bones["Wrist_R"].matrix.inverted()
                                            @ arm.pose.bones["Wrist_L"].matrix)
                            if wl_b is not None:
                                l_finger_run = {b.name: arm.pose.bones[b.name].matrix_basis.copy()
                                                for b in wl_b.children_recursive}
                            if g_ad is not None:
                                g_ad.action = g_prev[0]
                                if g_prev[0] is not None and g_prev[1] is not None:
                                    g_ad.action_slot = g_prev[1]
                c_len = len(clip_frames) - 1

                # Helper: apply scaled clip pose (before root placement) at integer or fractional u.
                # The walk's settings are bound as defaults, since it is called from the frame loop
                # after this loop has moved on to her next walk.
                def _apply_clip_local(u_val, frac_i, f_a_m, f_b_m, cspec=cspec, c_len=c_len,
                                      stop_start_idx=stop_start_idx, torso_amp=torso_amp, leg_amp=leg_amp,
                                      arms_level=arms_level, keep_names=keep_names, arm_src=arm_src,
                                      torso_bones=torso_bones, leg_bones=leg_bones, lk_share=lk_share, b1=b1,
                                      wl_in_wr=wl_in_wr, wl_in_wr_run=wl_in_wr_run,
                                      l_finger_bases=l_finger_bases, l_finger_run=l_finger_run):
                    stop_k_i = ease(u_val, (stop_start_idx, c_len)) if stop_start_idx < c_len else 0.0
                    t_amp_i = torso_amp + (1.0 - torso_amp) * stop_k_i
                    l_amp_i = leg_amp + (1.0 - leg_amp) * stop_k_i
                    ident_m = Matrix.Identity(4)
                    # When arms_level is set, capture the native clip's shoulder/arm orientation
                    # relative to a horizontal pelvis frame before torso_amp stands the spine up,
                    # so straightening a 45-deg sprint torso does not pitch the rifle up to chin level.
                    scap_seen = None
                    if arms_level and t_amp_i < 0.999 and not cspec.get("keep_arms", True):
                        for pb in arm.pose.bones:
                            pb.matrix_basis = (mix(f_a_m[pb.name], f_b_m[pb.name], frac_i)
                                               if frac_i > 1e-6 else f_a_m[pb.name].copy())
                        bpy.context.view_layer.update()
                        fwd_h = facing_of(arm, up)
                        left_h = up.cross(fwd_h).normalized()
                        lvl_q = Matrix((left_h, up, fwd_h)).transposed().to_quaternion()
                        scap_seen = {sd: lvl_q.inverted() @ arm.pose.bones[f"Scapula_{sd}"].matrix.to_quaternion()
                                     for sd in ("L", "R")}
                    for pb in arm.pose.bones:
                        if pb.name in keep_names:
                            pb.matrix_basis = arm_src[pb.name].copy()
                        else:
                            bm = mix(f_a_m[pb.name], f_b_m[pb.name], frac_i) if frac_i > 1e-6 else f_a_m[pb.name].copy()
                            if pb.name in torso_bones and t_amp_i < 0.999:
                                bm = mix(ident_m, bm, t_amp_i)
                            elif pb.name in leg_bones and l_amp_i < 0.999:
                                bm = mix(ident_m, bm, l_amp_i)
                            pb.matrix_basis = bm
                    bpy.context.view_layer.update()
                    if t_amp_i < 0.999:
                        hips_pb = arm.pose.bones["Root_M"]
                        dq_p = (hips_pb.matrix.to_3x3().to_quaternion()
                                @ arm.data.bones["Root_M"].matrix_local.to_3x3().to_quaternion().inverted())
                        cur_up = (dq_p @ up).normalized()
                        q_tilt = up.rotation_difference(cur_up)
                        turn_about(hips_pb, Quaternion().slerp(q_tilt, 1.0 - t_amp_i).inverted(), hips_pb.head.copy())
                    if scap_seen is not None:
                        fwd_h2 = facing_of(arm, up)
                        left_h2 = up.cross(fwd_h2).normalized()
                        lvl_q2 = Matrix((left_h2, up, fwd_h2)).transposed().to_quaternion()
                        for sd in ("L", "R"):
                            sc_pb = arm.pose.bones[f"Scapula_{sd}"]
                            want_sq = lvl_q2 @ scap_seen[sd]
                            now_sq = sc_pb.matrix.to_quaternion()
                            want_sq.make_compatible(now_sq)
                            sc_pb.matrix = Matrix.LocRotScale(sc_pb.matrix.translation,
                                                              now_sq.slerp(want_sq, 1.0 - stop_k_i),
                                                              sc_pb.matrix.to_scale())
                        bpy.context.view_layer.update()
                    if lk_share > 0.0:
                        take_back_thighs(arm, lk_share, ramp=0.15)
                    if wl_in_wr is not None:
                        # Place the left elbow below and outside the rifle barrel and clear of her
                        # chest, so the forearm comes to the handguard from underneath and the palm
                        # wraps onto it, rather than the elbow riding high or the forearm cutting in.
                        cur_wl_off = mix(wl_in_wr_run, wl_in_wr, stop_k_i) if wl_in_wr_run is not None else wl_in_wr
                        want_wl = arm.pose.bones["Wrist_R"].matrix @ cur_wl_off
                        sh_l = arm.pose.bones["Shoulder_L"].head
                        sp_c = arm.pose.bones["Spine2_M"].head
                        ch_l = (sh_l - arm.pose.bones["Shoulder_R"].head)
                        ch_l = ch_l.normalized() if ch_l.length > 1e-5 else Vector((1.0, 0.0, 0.0))
                        el_pole = 0.5 * (sh_l + want_wl.translation) - up * (0.22 / metres) + ch_l * (0.10 / metres)
                        lat_el = (el_pole - sp_c).dot(ch_l)
                        min_lat = 0.22 / metres
                        if lat_el < min_lat:
                            el_pole = el_pole + ch_l * (min_lat - lat_el)
                        # Seed forearm twist and wrist from the end-key rifle grip BEFORE reach()
                        # so Wrist_L.head stays exact (0 cm) and forearm twist splits cleanly.
                        for bn_l in ("ElbowPart1_L", "Wrist_L"):
                            if bn_l in arm.pose.bones and bn_l in b1:
                                arm.pose.bones[bn_l].matrix_basis = b1[bn_l].copy()
                        bpy.context.view_layer.update()
                        reach(arm, "L", want_wl.translation, pole=el_pole,
                              limb=("Shoulder", "Elbow", "Wrist"), pole_lock=True)
                        wl_pb = arm.pose.bones["Wrist_L"]
                        el_pb = arm.pose.bones["Elbow_L"]
                        part_pb = arm.pose.bones.get("ElbowPart1_L")
                        goal_q = want_wl.to_quaternion()
                        now_q = wl_pb.matrix.to_quaternion()
                        goal_q.make_compatible(now_q)
                        if part_pb is not None:
                            fore = (wl_pb.head - el_pb.head).normalized()
                            roll_w = wrap_angle(twist_angle(goal_q @ now_q.inverted(), fore))
                            turn_about(part_pb, Quaternion(fore, roll_w * 0.7), part_pb.head.copy())
                        wl_pb.matrix = Matrix.LocRotScale(wl_pb.matrix.translation, goal_q, wl_pb.matrix.to_scale())
                        for fn, fbm in l_finger_bases.items():
                            fb_use = mix(l_finger_run[fn], fbm, stop_k_i) if fn in l_finger_run else fbm.copy()
                            arm.pose.bones[fn].matrix_basis = fb_use
                        bpy.context.view_layer.update()
                    return stop_k_i

                # The run goes along its step_path: straight legs from the walk's start through each
                # corner's "point" to its end, turning only within each corner's "u" window of clip
                # frames, at the planted foot's speed or with smooth_momentum the clip's own, scaled
                # on each leg to the leg's length.
                sp = cspec["step_path"]
                corners = sp.get("corners", [])
                # Sample scaled ankle positions in clip-local space at every integer clip frame.
                al_loc, ar_loc, al_z_m, ar_z_m = [], [], [], []
                for ci in range(c_len + 1):
                    _apply_clip_local(float(ci), 0.0, clip_frames[ci], clip_frames[min(ci + 1, c_len)])
                    rh_i = flat(arm.pose.bones["Root_M"].head)
                    al_h = arm.pose.bones["Ankle_L"].head
                    ar_h = arm.pose.bones["Ankle_R"].head
                    al_loc.append(flat(al_h) - rh_i)
                    ar_loc.append(flat(ar_h) - rh_i)
                    al_z_m.append((arm.matrix_world @ al_h).z)
                    ar_z_m.append((arm.matrix_world @ ar_h).z)
                # Integrate physical foot-locked forward travel from whichever ankle is planted.
                ds_phys = [0.0]
                v_coast = 0.0
                for ci in range(1, c_len + 1):
                    lz = 0.5 * (al_z_m[ci - 1] + al_z_m[ci])
                    rz = 0.5 * (ar_z_m[ci - 1] + ar_z_m[ci])
                    wL = 1.0 / (1.0 + math.exp(max(-20.0, min(20.0, (lz - rz) / 0.012))))
                    wR = 1.0 - wL
                    dL = -(al_loc[ci] - al_loc[ci - 1]).dot(clip_fwd_dir)
                    dR = -(ar_loc[ci] - ar_loc[ci - 1]).dot(clip_fwd_dir)
                    ds_f = wL * dL + wR * dR
                    ds_nat = max(0.0, s_cum[ci] - s_cum[ci - 1])
                    if ci > c_len - 18:
                        # Final settle of RunStop: both feet grounded as hips ease into SetUp.
                        k_end = ease(ci, (c_len - 18, c_len))
                        ds_v = max(0.0, ds_f) * (1.0 - k_end) + ds_nat * k_end
                    else:
                        if ds_f < 0.0:
                            ds_v = v_coast * 0.85 if min(lz, rz) > 0.13 else 0.0
                        else:
                            ds_v = ds_f
                            v_coast = ds_f
                    ds_phys.append(ds_v)
                # Light 3-tap smoothing removes stance-handoff micro-jitter without blurring stops.
                ds_sm = [0.0]
                for ci in range(1, c_len + 1):
                    a_v = ds_phys[ci - 1] if ci > 1 else ds_phys[ci]
                    b_v = ds_phys[ci]
                    c_v = ds_phys[ci + 1] if ci < c_len else ds_phys[ci]
                    ds_sm.append(0.25 * a_v + 0.5 * b_v + 0.25 * c_v)
                ds_phys = ds_sm
                # Build polyline waypoints and segment headings in armature flat space.
                wps = [p0] + [flat(arm.matrix_world.inverted() @ Vector((c["point"][0], c["point"][1], 0.0)))
                              for c in corners] + [p1]
                seg_ths = [angle_of(wps[k + 1] - wps[k]) for k in range(len(wps) - 1)]
                u_mids = [0] + [int(round(0.5 * (c["u"][0] + c["u"][1]))) for c in corners] + [c_len]
                # A heading that holds along each leg and turns only within each corner's window.
                step_th = []
                for ci in range(c_len + 1):
                    th_i = seg_ths[0]
                    for ck, cdef in enumerate(corners):
                        u0_c, u1_c = float(cdef["u"][0]), float(cdef["u"][1])
                        th_i += wrap_angle(seg_ths[ck + 1] - seg_ths[ck]) * ease(ci, (u0_c, u1_c))
                    step_th.append(th_i)
                # Per-segment velocity integration: smooth_momentum uses the clip's own smooth
                # root-motion momentum curve scaled per segment to match physical stride ~1:1
                # (no mid-stride stalling or backward corner whiplash).
                smooth_mom = bool(sp.get("smooth_momentum", False))
                ds_drive = [0.0] + [max(0.0, s_cum[ci] - s_cum[ci - 1]) for ci in range(1, c_len + 1)] if smooth_mom else ds_phys
                seg_scales = []
                phys_ratios = []
                for k in range(len(wps) - 1):
                    ia, ib = u_mids[k], u_mids[k + 1]
                    l_drive = sum(ds_drive[ia + 1:ib + 1])
                    l_phys = sum(ds_phys[ia + 1:ib + 1])
                    l_want = (wps[k + 1] - wps[k]).length
                    seg_scales.append(l_want / max(1e-6, l_drive))
                    phys_ratios.append(l_want / max(1e-6, l_phys))
                print(f"{name}: {mname} step_path segment ratios {[round(s_r, 2) for s_r in phys_ratios]}")
                # Integrate hip positions forward along the heading. Without smooth_momentum her
                # hips also swing round the corner's planted "foot" as she turns, so it stays put.
                step_pos = [p0.copy()]
                s_acc = [0.0]
                for ci in range(1, c_len + 1):
                    seg_k = 0
                    while seg_k < len(seg_scales) - 1 and ci > u_mids[seg_k + 1]:
                        seg_k += 1
                    th_prev, th_cur = step_th[ci - 1], step_th[ci]
                    dth = wrap_angle(th_cur - th_prev)
                    dir_i = e1 * math.cos(th_cur) + e2 * math.sin(th_cur)
                    fwd_step = dir_i * (ds_drive[ci] * seg_scales[seg_k])
                    piv_shift = Vector((0.0, 0.0, 0.0))
                    if not smooth_mom and abs(dth) > 1e-6:
                        piv_foot = "L"
                        for cdef in corners:
                            if cdef["u"][0] <= ci <= cdef["u"][1]:
                                piv_foot = cdef.get("foot", "L")
                                break
                        r_loc = al_loc[ci - 1] if piv_foot == "L" else ar_loc[ci - 1]
                        r_prev = Quaternion(up, wrap_angle(th_prev - clip_fwd_ang)) @ r_loc
                        piv_shift = r_prev - (Quaternion(up, dth) @ r_prev)
                    step_pos.append(step_pos[-1] + piv_shift + fwd_step)
                    s_acc.append(s_acc[-1] + fwd_step.length)
                # Distribute tiny closure residual smoothly along travel so
                # step_pos[0] == p0 and step_pos[c_len] == p1 with 0.000 m endpoint error.
                resid = p1 - step_pos[-1]
                tot_acc = max(1e-6, s_acc[-1])
                for ci in range(c_len + 1):
                    step_pos[ci] = step_pos[ci] + resid * (s_acc[ci] / tot_acc)
                bank_deg = float(sp.get("bank_deg", 0.0))

                def clip_body(t, w0=w0, w1=w1, b0_start=b0_start, b1=b1, clip_frames=clip_frames, c_len=c_len,
                              clip_fwd_ang=clip_fwd_ang, b_in=b_in, b_out=b_out, e1=e1, e2=e2,
                              ground_pin=ground_pin, _apply_clip_local=_apply_clip_local, step_pos=step_pos,
                              step_th=step_th, bank_deg=bank_deg):
                    x = max(0.0, min(1.0, (t - w0) / (w1 - w0)))
                    u = x * c_len
                    idx = min(c_len - 1, int(u))
                    frac_u = u - idx
                    f_a, f_b = clip_frames[idx], clip_frames[idx + 1]
                    stop_k = _apply_clip_local(u, frac_u, f_a, f_b)
                    want = step_pos[idx].lerp(step_pos[idx + 1], frac_u)
                    th_c = step_th[idx] + wrap_angle(step_th[idx + 1] - step_th[idx]) * frac_u
                    bank_rad = 0.0
                    if bank_deg > 0.0:
                        dth_u = wrap_angle(step_th[idx + 1] - step_th[idx])
                        # Lean gently into turns (negative dth = right turn -> roll right).
                        bank_rad = max(-1.0, min(1.0, dth_u / 0.10)) * math.radians(bank_deg)
                    # Place root so hips track the path, rotated to heading.
                    cur_dir = e1 * math.cos(th_c) + e2 * math.sin(th_c)
                    hips_now = flat(arm.pose.bones["Root_M"].head)
                    turn = wrap_angle(th_c - clip_fwd_ang)
                    root_pb = arm.pose.bones["root"]
                    root_pb.matrix = (Matrix.Translation(want - hips_now)
                                      @ Matrix.Translation(hips_now)
                                      @ Quaternion(up, turn).to_matrix().to_4x4()
                                      @ Matrix.Translation(-hips_now) @ root_pb.matrix)
                    bpy.context.view_layer.update()
                    if abs(bank_rad) > 1e-4:
                        hips_pb = arm.pose.bones["Root_M"]
                        turn_about(hips_pb, Quaternion(cur_dir, -bank_rad), hips_pb.head.copy())
                    if ground_pin is not None:
                        # Prevent floor sinking without dragging hips down during natural push-off
                        # flight, so native vertical running bounce stays intact.
                        pin_w = 1.0 - stop_k
                        if pin_w > 1e-4:
                            al_z = (arm.matrix_world @ arm.pose.bones["Ankle_L"].head).z
                            ar_z = (arm.matrix_world @ arm.pose.bones["Ankle_R"].head).z
                            low_z = min(al_z, ar_z)
                            if low_z < float(ground_pin):
                                dz_g = (float(ground_pin) - low_z) * pin_w
                                root_pb.matrix = Matrix.Translation(up * (dz_g / metres)) @ root_pb.matrix
                                bpy.context.view_layer.update()
                    # Short end blends guarantee exact 0.000 m seam match with start and end keys,
                    # while keeping hips directly on want during blend_in so launch never shuffles backward.
                    if b_in > 0.0 and x < b_in:
                        k_b = ease(x, (0.0, b_in))
                        for pb in arm.pose.bones:
                            pb.matrix_basis = mix(b0_start[pb.name], pb.matrix_basis, k_b)
                        bpy.context.view_layer.update()
                        h_err = want - flat(arm.pose.bones["Root_M"].head)
                        root_pb.matrix = Matrix.Translation(h_err) @ root_pb.matrix
                        bpy.context.view_layer.update()
                    elif b_out > 0.0 and x > 1.0 - b_out:
                        k_b = ease(x, (1.0 - b_out, 1.0))
                        for pb in arm.pose.bones:
                            pb.matrix_basis = mix(pb.matrix_basis, b1[pb.name], k_b)
                        bpy.context.view_layer.update()

                walk_body[id(w)] = clip_body
                clip_walks.add(id(w))
                print(f"{name}: {mname} clip-runs {w0:.2f}-{w1:.2f} via {seq_names} "
                      f"(native {s_total * metres:.2f}m -> path {way.length * metres:.2f}m)")
                continue

            def heading(x, th0=th0, turn_in=turn_in, turn_out=turn_out, into=into, outof=outof, done=done, e1=e1, e2=e2):
                th = th0 + turn_in * ease(x, (0.0, into)) + turn_out * ease(x, (done - outof, done))
                return e1 * math.cos(th) + e2 * math.sin(th), th

            def path_at(t, w0=w0, w1=w1, p0=p0, way=way, accel=accel):
                x = (t - w0) / (w1 - w0)
                return p0 + way * glide(x, accel), heading(x)[0]

            settle_at = [settle]

            def body(t, w0=w0, w1=w1, b0=b0, b1=b1, settle_at=settle_at, path_at=path_at, heading=heading, angle_of=angle_of):
                """Her pose at <t> in the walk: her shape, then her hips put on the path and turned
                to its heading about themselves."""
                x = (t - w0) / (w1 - w0)
                shape = ease(x, (settle_at[0], 1.0))
                for pb in arm.pose.bones:
                    pb.matrix_basis = mix(b0[pb.name], b1[pb.name], shape)
                bpy.context.view_layer.update()
                hips_now = flat(arm.pose.bones["Root_M"].head)
                want, _ = path_at(t)
                turn = wrap_angle(heading(x)[1] - angle_of(facing_of(arm, up)))
                root_pb = arm.pose.bones["root"]
                root_pb.matrix = (Matrix.Translation(want - hips_now) @ Matrix.Translation(hips_now)
                                  @ Quaternion(up, turn).to_matrix().to_4x4() @ Matrix.Translation(-hips_now) @ root_pb.matrix)
                bpy.context.view_layer.update()

            walk_body[id(w)] = body
            left0 = e2
            # She steps off with the foot on the side she turns to.
            lead = w.get("lead") or ("L" if turn_in > 0 else "R")
            other = "R" if lead == "L" else "L"
            gap = flat(start["L"].translation - start["R"].translation)
            sign = {"L": 1.0 if gap.dot(left0) > 0 else -1.0}
            sign["R"] = -sign["L"]
            half = max(0.06 / metres, min(0.12 / metres, 0.5 * abs(gap.dot(left0))))
            if w.get("width") is not None:
                # Opt-in: her feet "width" metres apart (ankle to ankle) through the walk's middle
                # steps, as a walk sets them (about an eighth of her leg) rather than as wide as
                # the stance she walks from.
                half = 0.5 * float(w["width"]) / metres
            n = max(2, int(w["steps"]))
            pre, post, swing, closing = 0.3, 0.2, 0.8, float(w.get("closing", 0.6))
            beat = (w1 - w0) / (n + post)
            seed = sum(map(ord, mname)) % 11
            # Footfalls fall at even shares of her journey, her hips' travel and her turning
            # ("turn" metres a radian, 0.25), not of the time: a turn made while she slows gets
            # steps of its own, so her feet keep up with her hips.
            # The walking steps fit before she settles. The closing step follows.
            t_stop = min(w1 - post * beat, w0 + (w1 - w0) * settle)
            ts_ = [w0 + (t_stop - w0) * j / 200 for j in range(201)]
            cost, before = [], None
            for t_ in ts_:
                here = path_at(t_)
                cost.append(0.0 if before is None else cost[-1] + (here[0] - before[0]).length * metres
                            + float(w.get("turn", 0.25)) * before[1].angle(here[1]))
                before = here
            if w.get("stride_speed") is not None and cost[-1] > 0.0:
                # Opt-in: footfalls at even shares of a gait phase instead of the journey. A step
                # covers stride(v) ~ v^<stride_speed> of it, so steps are short as she sets off and
                # slows down and longest at her cruising speed, the cadence taking the rest
                # (a measured walk scales its stride by (v / v_clip)^0.45, clamped so the
                # longest step is at most 1.45 times the shortest: unclamped, the cruise steps
                # outgrow "stride" and her feet fall behind her hips).
                expo, dt_ = float(w["stride_speed"]), (t_stop - w0) / 200
                mean_v = cost[-1] / (t_stop - w0)
                lo = 1.4 / 1.45 ** (1.0 / max(expo, 1e-3))
                phase_ = [0.0]
                for j in range(1, len(cost)):
                    dc = cost[j] - cost[j - 1]
                    phase_.append(phase_[-1] + dc * min(1.4, max(lo, dc / dt_ / mean_v)) ** -expo)
                cost = phase_

            def at_cost(c, ts_=ts_, cost=cost):
                for j in range(1, len(ts_)):
                    if cost[j] >= c:
                        gap_ = cost[j] - cost[j - 1]
                        return ts_[j - 1] + (ts_[j] - ts_[j - 1]) * ((c - cost[j - 1]) / gap_ if gap_ > 1e-12 else 1.0)
                return ts_[-1]

            vary = float(w.get("vary", 0.1))
            # Half a step's travel before the first footfall (from a standstill the body has
            # only half a step on the standing foot), whole steps after, the last but one at the
            # stop and the last as she settles (below). Landing later lets her body run so far past
            # the standing foot that the leg stretches out behind her.
            span_k = max(1.0, n - 1.5)
            taus = [at_cost(cost[-1] * min(1.0, max(0.0, (k + 0.5 + (vary * math.sin(k * 2.39996 + seed) if k < n - 2 else 0.0)) / span_k)))
                    for k in range(n)]
            # The closing step lands as she starts to settle, so she goes down into a kneel or
            # into her end stance with both feet already placed, not on one foot.
            taus[-1] = min(w1 - post * beat, t_stop + max(0.6 * beat, 0.12 * (w1 - w0)))
            for k in range(1, n):
                taus[k] = max(taus[k], taus[k - 1] + 0.3 * beat)
            lift_m = float(w.get("lift", 0.06)) / metres
            step_max = float(w.get("stride", 0.42)) / metres
            track_m = float(w.get("track", 0.04)) / metres
            toe_off, heel_on = (math.radians(v) for v in w.get("roll", (25.0, 15.0)))
            events = {"L": [], "R": []}
            last = dict(start)
            last_faces = {"L": th0, "R": th0}
            limit = math.radians(float(w.get("pivot", 20.0)))

            def spun(m, faces, t, sd, toes=toes, heading=heading, w0=w0, w1=w1, limit=limit):
                """A planted foot turned on its ball once her body has turned more than <limit> from
                the way the foot was set down facing: a body turning over a planted foot twists the
                leg, where a person pivots the foot in place."""
                d = wrap_angle(heading((t - w0) / (w1 - w0))[1] - faces)
                over = math.copysign(max(0.0, abs(d) - limit), d)
                if abs(over) < 1e-6:
                    return m
                at = m @ toes[sd]
                return Matrix.Translation(at) @ Quaternion(up, over).to_matrix().to_4x4() @ Matrix.Translation(-at) @ m
            for k in range(n):
                sd = lead if k % 2 == 0 else other
                # Her foot leaves the ground at least 4 frames from any crewmate's lift: the swing
                # takes a little more or less of the step (0.66 to 0.9 of it) so two never step off
                # together. The footfall stays put.
                since = taus[k] - (taus[k - 1] if k else w0)
                # The closing step (onto the end key's feet) is short and quick: a long swing there
                # leaves her balanced on one foot set for the end pose while she is still moving.
                # The first step can be quicker too ("first", the share of its time in the air,
                # as "swing"), so her weight is over the other foot before this one lifts.
                base = closing if k == n - 1 else (float(w.get("first", swing)) if k == 0 else swing)
                options = [taus[k] - sw * since for sw in (base, base - 0.06, base + 0.06, base - 0.12, base + 0.1, base - 0.14)]

                def clear_of(l):
                    return min((abs(l - other_lift) for other_lift in team_lifts), default=1.0)

                lam = next((l for l in options if clear_of(l) >= 4.0 / span), max(options, key=clear_of))
                team_lifts.append(lam)
                my_lifts.append(lam)
                if k >= n - 2:
                    land, rolls, faces = end[sd], False, th0 + turn_in + turn_out
                else:
                    # A foot lands beside where her hips will be half a step on, turned as far as
                    # she will have turned by then.
                    # Where her body will be in the middle of this foot's time alone on the ground
                    # (from the other foot's lift to its landing), so she passes over it.
                    nxt = taus[k + 1]
                    hm, fm = path_at(min(w1, nxt - 0.5 * swing * (nxt - taus[k])))
                    # Never past where her hips stop: a step into a stop that lands beyond it
                    # leaves her body behind both feet.
                    if way.length > 1e-6:
                        unit = way.normalized()
                        stop = way.length - 0.15 / metres
                        gone = (hm - p0).dot(unit)
                        if gone > stop:
                            hm = hm - unit * (gone - stop)
                    left = up.cross(fm).normalized()
                    place = hm + up * start[sd].translation.dot(up) + left * sign[sd] * half
                    # No further than "stride" metres (0.42) ahead of the other foot: a longer step
                    # (a first step from a standstill, most often) spreads her feet so far apart
                    # that her hips must drop to reach both.
                    planted_other = last[other if sd == lead else lead].translation
                    ahead_of = (place - planted_other).dot(fm)
                    if ahead_of > step_max:
                        place = place - fm * (ahead_of - step_max)
                    turn = f0_.rotation_difference(fm)
                    if w.get("toe_out") is not None:
                        # Opt-in: the foot pointed along her heading, turned out "toe_out"
                        # degrees, not at the start pose's own angle: a stance with a foot turned
                        # well out walks with that foot sideways to her otherwise.
                        toe_way = flat(start[sd].to_3x3() @ toes[sd]).normalized()
                        want = Quaternion(up, sign[sd] * math.radians(float(w["toe_out"]))) @ fm
                        turn = toe_way.rotation_difference(flat(want).normalized())
                    land, rolls = Matrix.LocRotScale(place, turn @ start[sd].to_quaternion(), start[sd].to_scale()), True
                    faces = heading((min(w1, nxt - 0.5 * swing * (nxt - taus[k])) - w0) / (w1 - w0))[1]
                events[sd].append((lam, taus[k], last[sd], land, rolls, last_faces[sd], faces))
                last[sd], last_faces[sd] = land, faces

            def rolled(m, r, pivot, sd, toes=toes, heel=heel):
                if abs(r) < 1e-6:
                    return m
                back = flat(m.translation - m @ toes[sd])
                axis = back.normalized().cross(up).normalized()
                at = {"toe": m @ toes[sd], "heel": m @ heel[sd]}.get(pivot, m.translation)
                return Matrix.Translation(at) @ Quaternion(axis, r).to_matrix().to_4x4() @ Matrix.Translation(-at) @ m

            def foot(sd, t, events=events, rolled=rolled, beat=beat, start=start, lift_m=lift_m,
                     toe_off=toe_off, heel_on=heel_on, pre=pre, post=post, track_m=track_m, sign=sign, path_at=path_at,
                     spun=spun, start_t=w0):
                """Where a foot is at <t>: planted, rolling up on its toes before it lifts, swinging
                (eased off and down, toes from pointing down to up), or rolling down off its
                heel after it lands. + raises the heel, - the toes."""
                prev_tau, prev_rolls, here, here_faces = None, False, start[sd], events[sd][0][5] if events[sd] else 0.0
                for lam, tau, m0, m1, rolls, faces0, faces1 in events[sd]:
                    if t < lam:
                        m0 = spun(m0, faces0, t, sd)
                        r, pivot = 0.0, "toe"
                        if prev_rolls and t < prev_tau + post * beat:
                            r, pivot = -heel_on * (1.0 - ease(t, (prev_tau, prev_tau + post * beat))), "heel"
                        rise_from = max(lam - pre * beat, start_t)
                        if t > rise_from:
                            r, pivot = toe_off * ease(t, (rise_from, lam)), "toe"
                        return rolled(m0, r, pivot, sd)
                    if t <= tau:
                        # It lifts turned as far as it had pivoted, and lands turned to agree with
                        # her body then, pivoting on round to its own way as she finishes turning.
                        m0 = spun(m0, faces0, lam, sd)
                        m1 = spun(m1, faces1, tau, sd)
                        x = (t - lam) / (tau - lam)
                        # Eased off the ground and down again: the toe-off roll before it gives the
                        # lift its briskness, and a foot leaving at full speed jerks the leg.
                        go = x * x * (3.0 - 2.0 * x)
                        place = m0.translation.lerp(m1.translation, go) + up * lift_m * math.sin(math.pi * x ** 0.7)
                        # Out to her own side mid-swing ("track", 0.04), so the swinging foot
                        # passes beside the planted one.
                        place += up.cross(path_at(t)[1]).normalized() * sign[sd] * track_m * math.sin(math.pi * x)
                        q0, q1 = m0.to_quaternion(), m1.to_quaternion()
                        q1.make_compatible(q0)
                        smooth = x * x * (3.0 - 2.0 * x)
                        r = toe_off + ((-heel_on if rolls else 0.0) - toe_off) * smooth
                        # In the air the foot rolls about its toe while the toes point down and about
                        # its heel once they point up, the pivots it lifts and lands on, so the ankle
                        # does not jump at lift-off or landing.
                        return rolled(Matrix.LocRotScale(place, q0.slerp(q1, smooth), m0.to_scale()), r, "toe" if r > 0 else "heel", sd)
                    prev_tau, prev_rolls, here, here_faces = tau, rolls, m1, faces1
                r = -heel_on * (1.0 - ease(t, (prev_tau, prev_tau + post * beat))) if prev_rolls else 0.0
                return rolled(spun(here, here_faces, t, sd), r, "heel", sd)

            def swinging(sd, t, events=events):
                """How grounded a foot is: 1 planted, easing to 0 over the first part of a swing
                and back to 1 between 35% and 85% of it."""
                for lam, tau, *_ in events[sd]:
                    if lam <= t <= tau:
                        x = (t - lam) / (tau - lam)
                        # Counted fully again well before it lands, so the hips are low enough for
                        # the leg to reach the ground: counted late, the foot hangs short and snaps
                        # down as it lands.
                        return max(1.0 - ease(x, (0.0, 0.3)), ease(x, (0.35, 0.85)))
                return 1.0

            # She settles once the closing step is down, not on one foot.
            settle_at[0] = min(0.95, max(settle, (taus[-1] - w0) / (w1 - w0)))

            def shape_at(t, w0=w0, w1=w1, settle_at=settle_at):
                return ease((t - w0) / (w1 - w0), (settle_at[0], 1.0))

            walk_feet[id(w)] = foot
            walk_info[id(w)] = (foot, swinging, shape_at, dict(sign))
            print(f"{name}: {mname} walks {w0:.2f}-{w1:.2f}, {n} steps off the {lead} foot, turning "
                  f"{math.degrees(turn_in):+.0f} then {math.degrees(turn_out):+.0f} degrees, lands at "
                  + ", ".join(f"{1 + t_ * span:.0f}" for t_ in taus))

        twist, hands = part.get("twist"), part.get("hands")
        bend, look = part.get("bend"), part.get("look")
        dyn = part.get("dynamics")
        breathe_cfg = part.get("breathe")
        breathe_deltas = {}
        if breathe_cfg:
            idle_act = action_for(arm, spec["formation_clip"][mname])
            bf0, bf1 = idle_act.frame_range
            bspan = max(1, int(bf1 - bf0))
            b_off = int(breathe_cfg.get("offset", 0))
            for bn in breathe_cfg.get("bones", ("Spine1_M", "Spine2_M", "Chest_M", "Neck_M", "Head_M")):
                fcs = rotation_curves(idle_act, bn)
                if fcs:
                    q_first = Quaternion([fc.evaluate(bf0) for fc in fcs]).normalized().inverted()
                    breathe_deltas[bn] = [
                        (q_first @ Quaternion([fc.evaluate(bf0 + (f_ - 1 + b_off) % bspan) for fc in fcs]).normalized()).normalized()
                        for f_ in range(1, length + 1)
                    ]
        spine_spring = [None, Vector((0.0, 0.0, 0.0))]
        coat_springs = {}
        dt_frame = 1.0 / scene.render.fps
        def end_fade(fr, margin=14.0):
            return max(0.0, min(1.0, (fr - 1) / margin, (length - fr) / margin))
        twist_sign = None
        twist_signs = {}
        last_rise = None
        knees = {}
        palms = {}
        hang_memo = {"L": {}, "R": {}}
        hang_pole = {"L": {}, "R": {}}
        heel_memo = {"L": None, "R": None}
        coat_turn = 0.0
        slide_axis = part_axis(props[hands["prop"]], hands["bone"]) if hands and ("slide" in hands or "wrap" in hands) else None
        grips = {}
        if hands:
            w0 = a[hands["prop"]]["world"][hands["bone"]]
            sides = hands.get("sides", {"L": None, "R": None})
            for side in sides:
                span_ = sides[side] if isinstance(sides, dict) and sides[side] else (hands["until"], hands["release"])
                grips[side] = (w0.inverted() @ arm.matrix_world @ a[mname]["pose"][f"Wrist_{side}"], span_)
        for f in range(1, length + 1):
            t = (f - 1) / span
            walking = walk_at(t)
            i, s = segment_at(t)
            (t0, t1), steps = segments[i]
            gait = {side: stride(steps[side], t) if side in steps else (s, 0.0) for side in ("L", "R")}
            # The body goes as far as its feet have, on average: a body gliding on at a steady rate
            # runs ahead of a planted foot until the leg cannot reach it and drags it along.
            if steps:
                s = (gait["L"][0] + gait["R"][0]) / 2
            for pb in arm.pose.bones:
                pb.matrix_basis = mix(poses[i][1][pb.name], poses[i + 1][1][pb.name], s)
            bpy.context.view_layer.update()
            is_clip_walk = walking is not None and id(walking) in clip_walks
            # For clip-driven runs, capture standing thighs before the clip overrides the legs
            # so follow_thighs drives the coat cleanly over the donor running thighs.
            thighs = thigh_lines(arm) if (part.get("coat") and is_clip_walk) else None
            if walking is not None:
                walk_body[id(walking)](t)
            else:
                last_rise = None
            if part.get("coat") and not is_clip_walk:
                thighs = thigh_lines(arm)
            if steps and t0 < t < t1:
                # Knees a little bent while she steps: poses that stand on straight legs leave no
                # reach for a planted foot as the hips pass over it.
                sink = crouch * math.sin(math.pi * (t - t0) / (t1 - t0))
                hips = arm.pose.bones["Root_M"]
                hips.matrix = Matrix.Translation(-up * sink) @ hips.matrix
                bpy.context.view_layer.update()
            if walking is not None and not is_clip_walk:
                # The standing leg straight: her hips sit at the height that leg reaches (a little
                # short of full length), so they rise over the standing foot and fall as her feet
                # part, and only the swinging leg bends. Faded in from the walk's start and out at
                # its end, and kept out of a settle into a crouch or kneel, which bends the legs
                # on purpose. A leg that cannot reach always brings the hips down.
                foot_at, swinging, shape_at, side_sign = walk_info[id(walking)]
                x = (t - walking["from"]) / (walking["to"] - walking["from"])
                fade = min(1.0, 6.0 * math.sin(math.pi * x))
                # The pelvis turns with the stride, the forward foot's hip forward (up to 10
                # degrees), and the spine turns back so her chest stays steady: the legs reach
                # further, so the hips need not drop so far between her feet.
                apart = (foot_at("L", t).translation - foot_at("R", t).translation).dot(facing_of(arm, up))
                yaw = -side_sign["L"] * max(-1.0, min(1.0, apart * metres / 0.5)) * math.radians(10.0) * fade * (1.0 - shape_at(t))
                if abs(yaw) > 1e-5:
                    hips = arm.pose.bones["Root_M"]
                    turn_about(hips, Quaternion(up, yaw), hips.head.copy())
                    spine = arm.pose.bones["Spine1_M"]
                    turn_about(spine, Quaternion(up, -yaw), spine.head.copy())
                # Opt-in "sway" (metres): her hips carried across over whichever foot bears her
                # weight, so the walk is not wooden.
                if walking.get("sway"):
                    weight = fade * (1.0 - shape_at(t))
                    left_way = up.cross(facing_of(arm, up)).normalized()
                    across = side_sign["L"] * (swinging("L", t) - swinging("R", t))
                    hips = arm.pose.bones["Root_M"]
                    hips.matrix = Matrix.Translation(left_way * (float(walking["sway"]) / metres) * across * weight) @ hips.matrix
                    bpy.context.view_layer.update()
                # Each foot counts as far as it is grounded: easing out early in its swing and back
                # in before it lands, so the height never jumps as a foot lifts or lands.
                room = min(math.sqrt(max(leg[sd] ** 2 - flat(arm.pose.bones[f"Hip_{sd}"].head - foot_at(sd, t).translation).length ** 2, 0.0))
                           - (arm.pose.bones[f"Hip_{sd}"].head - foot_at(sd, t).translation).dot(up)
                           + (1.0 - swinging(sd, t)) * 0.15 / metres for sd in ("L", "R"))
                rise = room * fade * (1.0 - shape_at(t)) if room > 0.0 else room * fade
                if walking.get("level") is not None:
                    # Opt-in "level" (metres): her hips rise no more than that above the keys' own
                    # height, so a stance with a knee bent walks off with its knees still a little
                    # bent rather than straightening and lifting her body.
                    rise = min(rise, float(walking["level"]) / metres)
                # The hips rise at most 0.8 cm a frame and fall at most 1.5, so a foot taking or
                # giving its weight does not throw them up or drop them.
                if last_rise is not None:
                    rise = max(last_rise - 0.015 / metres, min(rise, last_rise + 0.008 / metres))
                last_rise = rise
                hips = arm.pose.bones["Root_M"]
                hips.matrix = Matrix.Translation(up * rise) @ hips.matrix
                bpy.context.view_layer.update()
            if bend and bend.get("hip"):
                k = window_weight(bend["window"], t)
                if k > 0.0:
                    # Opt-in anterior pelvic tilt about her horizontal side axis, applied before
                    # leg IK so both feet stay planted while her torso folds forward from the hips.
                    hips = arm.pose.bones["Root_M"]
                    ahead = hips.matrix.to_3x3() @ arm.data.bones["Root_M"].matrix_local.to_3x3().inverted() @ Vector((0, 0, 1))
                    ahead = (ahead - up * ahead.dot(up)).normalized()
                    turn_about(hips, Quaternion(up.cross(ahead).normalized(), math.radians(float(bend["hip"])) * k), hips.head.copy())
            if dyn and dyn.get("weight") and walking is None and steps and t0 < t < t1:
                # Opt-in gentle lateral weight-shift over the stance foot before leg IK, using a
                # smooth raised^2 envelope with no vertical hip drop so straight standing knees
                # never buckle or pop.
                w_amt = float(dyn["weight"]) * end_fade(f)
                left_way = up.cross(facing_of(arm, up)).normalized()
                rL, rR = gait["L"][1], gait["R"][1]
                lat = (rL * rL - rR * rR) * (-0.012 * w_amt) / metres
                if abs(lat) > 1e-6:
                    hips = arm.pose.bones["Root_M"]
                    hips.matrix = Matrix.Translation(left_way * lat) @ hips.matrix
                    bpy.context.view_layer.update()
            clip_to_hold = (bool(clip_walks) and not steps
                            and keys[i].get("pose") == "to" and keys[i + 1].get("pose") == "to")
            for side in ("L", "R"):
                if is_clip_walk or clip_to_hold:
                    knees.pop(side, None)
                    continue
                if walking is not None:
                    placed = walk_feet[id(walking)](side, t)
                    rest_b = arm.data.bones
                    toes_way = placed.to_3x3() @ (rest_b[f"Ankle_{side}"].matrix_local.to_3x3().inverted()
                                                  @ (rest_b[f"Toes_{side}"].head_local - rest_b[f"Ankle_{side}"].head_local))
                    toes_way -= up * toes_way.dot(up)
                    reach(arm, side, placed.translation, limb=("Hip", "Knee", "Ankle"),
                          pole=knee_aim(arm, side, placed.translation, metres, knees.setdefault(side, {}), toes_way,
                                        walk_info[id(walking)][2](t)))
                    ankle = arm.pose.bones[f"Ankle_{side}"]
                    ankle.matrix = Matrix.LocRotScale(ankle.matrix.translation, placed.to_quaternion(), ankle.matrix.to_scale())
                    bpy.context.view_layer.update()
                    if ANAT["on"]:
                        foot_limits(arm, side)
                    continue
                p0, p1 = poses[i][2][side], poses[i + 1][2][side]
                g, raised = gait[side]
                # Opt-in per key: "lift" (metres) for the steps that bring her to it, low for a
                # foot that slides just clear of the ground, and "arc" ({side: [forward, left]}
                # metres in her facing) bowing that foot's way out at mid-step, round a planted foot
                # it would otherwise pass through.
                lands = keys[i + 1]
                high = lands.get("lift", lift * metres)
                high = high.get(side, lift * metres) if isinstance(high, dict) else high
                heel0 = float(keys[i].get("heel", {}).get(side, 0.0))
                heel1 = float(keys[i + 1].get("heel", {}).get(side, 0.0))
                if ANAT["on"] and (heel0 > 0.0 or heel1 > 0.0):
                    # Reverse-foot ball-pivot: keep the ball (Toes head) anchored on its path while
                    # the heel rises and lowers in step with the shin so ankle pitch stays in range
                    # and the toes stay flat on the ground.
                    rest_b = arm.data.bones
                    toe_off = rest_b[f"Ankle_{side}"].matrix_local.inverted() @ rest_b[f"Toes_{side}"].head_local
                    ball = (p0 @ toe_off).lerp(p1 @ toe_off, g) + up * float(high) / metres * raised
                    if side in lands.get("arc", {}):
                        facing_now = facing_of(arm, up)
                        bow = lands["arc"][side]
                        ball += (facing_now * float(bow[0]) + up.cross(facing_now).normalized() * float(bow[1])) / metres * raised
                    flat0, flat1 = poses[i][3][side], poses[i + 1][3][side]
                    q0, q1 = flat0.to_quaternion(), flat1.to_quaternion()
                    q1.make_compatible(q0)
                    q_flat = q0.slerp(q1, g)
                    m_flat = Matrix.LocRotScale(ball - (q_flat @ toe_off), q_flat, p0.to_scale())
                    back = m_flat.translation - ball
                    back -= up * back.dot(up)
                    piv_axis = back.normalized().cross(up).normalized()
                    flat_fwd = -(back.normalized())

                    def ankle_for(deg):
                        return (Matrix.Translation(ball) @ Quaternion(piv_axis, math.radians(deg)).to_matrix().to_4x4()
                                @ Matrix.Translation(-ball) @ m_flat)

                    leg_names = [f"{n}_{side}" for n in ("Hip", "HipPart1", "Knee", "KneePart1", "Ankle", "Toes")
                                 if f"{n}_{side}" in arm.pose.bones]
                    leg_base = {n: arm.pose.bones[n].matrix_basis.copy() for n in leg_names}
                    km_snap = dict(knees.setdefault(side, {}))

                    def try_alpha(deg, commit=False):
                        for n, bm in leg_base.items():
                            arm.pose.bones[n].matrix_basis = bm.copy()
                        bpy.context.view_layer.update()
                        m_ank = ankle_for(deg)
                        km = knees[side] if commit else dict(km_snap)
                        # Track the knee cleanly over the planted foot rather than letting a
                        # blended standing pose pull the knee sideways during a kneel rise.
                        pole = knee_aim(arm, side, m_ank.translation, metres, km, flat_fwd, pose=0.0)
                        reach(arm, side, m_ank.translation, pole=pole, limb=("Hip", "Knee", "Ankle"))
                        ank_b = arm.pose.bones[f"Ankle_{side}"]
                        ank_b.matrix = Matrix.LocRotScale(ank_b.matrix.translation, m_ank.to_quaternion(), ank_b.matrix.to_scale())
                        bpy.context.view_layer.update()
                        return ankle_dorsi_deg(arm, side)[0]

                    alpha = heel0 * (1.0 - g) + heel1 * g
                    pitch = try_alpha(alpha)
                    lo_p, hi_p = -ANKLE["down"] + 6.0, ANKLE["up"] - 4.0
                    if pitch < lo_p or pitch > hi_p:
                        goal_p = lo_p if pitch < lo_p else hi_p
                        for _ in range(4):
                            step_d = 1.0 if alpha + 1.0 <= ANKLE["toes"] else -1.0
                            dp = (try_alpha(alpha + step_d) - pitch) / step_d
                            if abs(dp) < 0.05:
                                break
                            alpha = max(0.0, min(ANKLE["toes"], alpha + (goal_p - pitch) / dp))
                            pitch = try_alpha(alpha)
                            if lo_p <= pitch <= hi_p:
                                break
                    prev_a = heel_memo[side]
                    if prev_a is not None and abs(alpha - prev_a) > 6.0:
                        cand = prev_a + math.copysign(6.0, alpha - prev_a)
                        cand_p = try_alpha(cand)
                        if -ANKLE["down"] + 2.0 <= cand_p <= ANKLE["up"] - 2.0:
                            alpha = cand
                    heel_memo[side] = alpha
                    try_alpha(alpha, commit=True)
                    set_toe_ext(arm, side, alpha, piv_axis)
                    foot_limits(arm, side, allow_toes=False)
                    continue
                heel_memo[side] = None
                target = p0.translation.lerp(p1.translation, g) + up * float(high) / metres * raised
                if side in lands.get("arc", {}):
                    facing_now = facing_of(arm, up)
                    bow = lands["arc"][side]
                    target += (facing_now * float(bow[0]) + up.cross(facing_now).normalized() * float(bow[1])) / metres * raised
                toes_way, toes_w = None, 1.0
                if ANAT["on"]:
                    # The knee hinges over the way the foot points.
                    toes_way, toes_w = toes_lead(arm, side, mix(p0, p1, g), up)
                pole = knee_aim(arm, side, target, metres, knees.setdefault(side, {}), toes_way,
                                pose=(max(0.0, 1.0 - raised) if ANAT["on"] else 1.0), toes_weight=toes_w)
                reach(arm, side, target, pole=pole, limb=("Hip", "Knee", "Ankle"))
                ankle = arm.pose.bones[f"Ankle_{side}"]
                ankle.matrix = Matrix.LocRotScale(ankle.matrix.translation, mix(p0, p1, g).to_quaternion(), ankle.matrix.to_scale())
                bpy.context.view_layer.update()
                if ANAT["on"]:
                    foot_limits(arm, side)
            if thighs is not None:
                coat_turn = max(coat_turn, follow_thighs(arm, thighs))
            if dyn and dyn.get("coat"):
                # Opt-in underdamped cloth inertia on coat panels after follow_thighs, faded cleanly
                # to zero at both endpoints so Idle and IdleDeployed silhouettes stay exact.
                c_cfg = dyn["coat"] if isinstance(dyn["coat"], dict) else {}
                cf_hz, czeta = float(c_cfg.get("f", 2.8)), float(c_cfg.get("zeta", 0.62))
                ef_c = end_fade(f, 16.0)
                for pb_c in arm.pose.bones:
                    if not pb_c.name.startswith("Cloth_"):
                        continue
                    loc_c, rot_c, scl_c = pb_c.matrix_basis.decompose()
                    st_c = coat_springs.get(pb_c.name, (None, Vector((0.0, 0.0, 0.0))))
                    cur_c, vel_c = step_spring_quat(st_c[0], st_c[1], rot_c, cf_hz, czeta, dt_frame)
                    coat_springs[pb_c.name] = (cur_c, vel_c)
                    rot_out = rot_c.slerp(cur_c, ef_c)
                    pb_c.matrix_basis = Matrix.LocRotScale(loc_c, rot_out, scl_c)
                bpy.context.view_layer.update()
            # A list of twists turns her spine in each of its windows in turn, each choosing
            # its side once.
            for ti, tw in enumerate(twist if isinstance(twist, list) else ([twist] if twist else [])):
                win = tw["window"]
                if len(win) == 4:
                    k = ease(t, win[:2]) * (1.0 - ease(t, win[2:]))
                else:
                    k = 0.0 if t <= win[0] or t >= win[1] else math.sin(math.pi * (t - win[0]) / (win[1] - win[0]))
                if k > 0.0:
                    # The side is chosen once, when the turn begins: chosen afresh each frame, it
                    # flips when the prop comes straight ahead and the torso snaps across.
                    if twist_signs.get(ti) is None and "side" in tw:
                        twist_signs[ti] = 1.0 if float(tw["side"]) > 0 else -1.0
                    if twist_signs.get(ti) is None:
                        hips = arm.pose.bones["Root_M"]
                        ahead = arm.matrix_world.to_3x3() @ (hips.matrix.to_3x3() @ arm.data.bones["Root_M"].matrix_local.to_3x3().inverted() @ Vector((0, 0, 1)))
                        goal = b[tw["toward"][0]]["world"][tw["toward"][1]].translation - arm.matrix_world @ hips.head
                        twist_signs[ti] = 1.0 if ahead.x * goal.y - ahead.y * goal.x > 0 else -1.0
                    twist_sign = twist_signs[ti]
                    spine = ("Spine1_M", "Spine2_M", "Chest_M")
                    q = Quaternion(up, twist_sign * math.radians(float(tw["degrees"])) * k / len(spine))
                    for bone in spine:
                        turn_about(arm.pose.bones[bone], q, arm.pose.bones[bone].head.copy())
            if bend:
                k = window_weight(bend["window"], t)
                if k > 0.0:
                    # Forward from the waist: the spine turns about her side axis, so her chest
                    # and arms go down and ahead (the gunner bending to set the barrel down).
                    hips = arm.pose.bones["Root_M"]
                    ahead = hips.matrix.to_3x3() @ arm.data.bones["Root_M"].matrix_local.to_3x3().inverted() @ Vector((0, 0, 1))
                    if bend.get("hip"):
                        ahead = ahead - up * ahead.dot(up)
                    ahead.normalize()
                    spine = ("Spine1_M", "Spine2_M", "Chest_M")
                    q = Quaternion(up.cross(ahead).normalized(), math.radians(float(bend["degrees"])) * k / len(spine))
                    for bone in spine:
                        turn_about(arm.pose.bones[bone], q, arm.pose.bones[bone].head.copy())
            if dyn and dyn.get("spine"):
                # Opt-in second-order spine follow-through: the upper body lags slightly behind
                # rapid pelvis turns and settles softly, running before hand IK so prop grips hold.
                s_cfg = dyn["spine"] if isinstance(dyn["spine"], dict) else {}
                sf_hz = float(s_cfg.get("f", 3.6))
                szeta = float(s_cfg.get("zeta", 0.82))
                s_share = float(s_cfg.get("share", 0.55))
                s_max = math.radians(float(s_cfg.get("max_deg", 10.0)))
                q_root = arm.pose.bones["Root_M"].matrix.to_quaternion().normalized()
                spine_spring[0], spine_spring[1] = step_spring_quat(spine_spring[0], spine_spring[1], q_root, sf_hz, szeta, dt_frame)
                q_lag = spine_spring[0] @ q_root.inverted()
                ax_l, ang_l = q_lag.to_axis_angle()
                if ang_l > math.pi:
                    ang_l -= 2.0 * math.pi
                ang_l = max(-s_max, min(s_max, ang_l * s_share)) * end_fade(f, 16.0)
                if abs(ang_l) > 1e-5:
                    spine = ("Spine1_M", "Spine2_M", "Chest_M")
                    q_sp_step = Quaternion(ax_l, ang_l / len(spine))
                    for bone in spine:
                        turn_about(arm.pose.bones[bone], q_sp_step, arm.pose.bones[bone].head.copy())
            if breathe_deltas:
                # Opt-in moving-hold breathing from the member's own Idle clip, faded cleanly to
                # zero at both endpoints and applied before hand IK so prop grips never slip.
                b_fade = float(breathe_cfg.get("fade", 20.0))
                b_scale = float(breathe_cfg.get("scale", 0.6)) * end_fade(f, b_fade)
                if b_scale > 1e-4:
                    for bn, dlist in breathe_deltas.items():
                        pb_b = arm.pose.bones.get(bn)
                        if pb_b is None:
                            continue
                        loc_b, rot_b, scl_b = pb_b.matrix_basis.decompose()
                        d_q = Quaternion().slerp(dlist[f - 1], b_scale)
                        pb_b.matrix_basis = Matrix.LocRotScale(loc_b, (rot_b @ d_q).normalized(), scl_b)
                    bpy.context.view_layer.update()
            look_w = 0.0
            if look:
                k = window_weight(look["window"], t)
                look_w = k
                if k > 0.0:
                    # Neck and head turn her face towards where the second state has a prop's
                    # bone, the neck taking half the turn.
                    goal = arm.matrix_world.inverted() @ b[look["at"][0]]["world"][look["at"][1]].translation
                    rest_head = arm.data.bones["Head_M"].matrix_local.to_3x3().inverted()
                    for bone, share in (("Neck_M", 0.5), ("Head_M", 1.0)):
                        head = arm.pose.bones["Head_M"]
                        face = (head.matrix.to_3x3() @ rest_head @ Vector((0, 0, 1))).normalized()
                        want = (goal - head.head).normalized()
                        if look.get("level"):
                            # Only the way she faces turns, about the vertical, so she looks
                            # towards the prop without dropping her head to it.
                            face = (face - up * face.dot(up)).normalized()
                            want = (want - up * want.dot(up)).normalized()
                        turn = face.rotation_difference(want)
                        limit = math.radians(float(look.get("limit", 70)))
                        if turn.angle > limit:
                            turn = Quaternion().slerp(turn, limit / turn.angle)
                        pb = arm.pose.bones[bone]
                        turn_about(pb, Quaternion().slerp(turn, k * share), pb.head.copy())
            if dyn and dyn.get("head_lead") and look_w < 0.99 and not is_clip_walk:
                # Opt-in head lead on turns: peek upcoming key pelvis facing a few frames ahead so
                # the head initiates turns naturally before the shoulders follow. Include the root
                # bone transform so anchored states do not see a spurious constant yaw offset.
                lead_f = float(dyn.get("head_lead_frames", 7.0))
                t_ah = min(1.0, t + lead_f / span)
                ia, sa = segment_at(t_ah)
                rm_now = arm.pose.bones["Root_M"].matrix.to_3x3()
                rm_rest_inv = arm.data.bones["Root_M"].matrix_local.to_3x3().inverted()
                f_now = flat(rm_now @ rm_rest_inv @ Vector((0, 0, 1)))
                root_b = arm.data.bones.get("root")
                root_ah = (root_b.matrix_local @ mix(poses[ia][1]["root"], poses[ia + 1][1]["root"], sa)
                           @ root_b.matrix_local.inverted()) if root_b else Matrix.Identity(4)
                rm_ah = (root_ah @ arm.data.bones["Root_M"].matrix_local
                         @ mix(poses[ia][1]["Root_M"], poses[ia + 1][1]["Root_M"], sa)).to_3x3()
                f_ah = flat(rm_ah @ rm_rest_inv @ Vector((0, 0, 1)))
                if f_now.length > 1e-4 and f_ah.length > 1e-4:
                    f_now.normalize()
                    f_ah.normalize()
                    dyaw = math.atan2(f_now.cross(f_ah).dot(up), f_now.dot(f_ah))
                    dyaw = max(-math.radians(16.0), min(math.radians(16.0), dyaw))
                    dyaw *= float(dyn["head_lead"]) * (1.0 - look_w) * end_fade(f, 16.0)
                    if abs(dyaw) > 1e-4:
                        turn_about(arm.pose.bones["Neck_M"], Quaternion(up, 0.35 * dyaw), arm.pose.bones["Neck_M"].head.copy())
                        turn_about(arm.pose.bones["Head_M"], Quaternion(up, 0.65 * dyaw), arm.pose.bones["Head_M"].head.copy())
            hang = part.get("hang")
            if hang:
                # Opt-in "hang" {window, elbow, ahead, route}: her arms hang towards the ground,
                # the elbows a little bent, while her body is bent over (kneeling, setting a prop
                # down): an arm posed from her chest points out behind her once she bends. A grab
                # still takes a hand it holds.
                k_h = window_weight(hang["window"], t)
                if k_h > 0.0:
                    world_down = (arm.matrix_world.inverted().to_3x3() @ Vector((0.0, 0.0, -1.0))).normalized()
                    ahead_h = facing_of(arm, -world_down)
                    names = [f"{n}_{sd}" for sd in ("L", "R") for n in ("Scapula", "Shoulder", "ShoulderPart1", "Elbow", "ElbowPart1", "Wrist")
                             if f"{n}_{sd}" in arm.pose.bones]
                    hung_from = {n: arm.pose.bones[n].matrix_basis.copy() for n in names}
                    own_hand = {sd: arm.pose.bones[f"Wrist_{sd}"].head.copy() for sd in ("L", "R")}
                    for sd in ("L", "R"):
                        sh_b, el_b, wr_b = (arm.pose.bones[f"{n}_{sd}"] for n in ("Shoulder", "Elbow", "Wrist"))
                        a_l, b_l = (el_b.head - sh_b.head).length, (wr_b.head - el_b.head).length
                        fold = math.radians(float(hang.get("elbow", 20.0)))
                        reach_l = math.sqrt(a_l * a_l + b_l * b_l + 2.0 * a_l * b_l * math.cos(fold))
                        way = (world_down + ahead_h * math.tan(math.radians(float(hang.get("ahead", 10.0))))).normalized()
                        was = ANAT["on"]
                        ANAT["on"] = True
                        if hang.get("route") is not None:
                            # Opt-in "route" (metres): the hand goes on its way about the
                            # shoulder from the pose's own to hanging, kept that far out of her
                            # body (BODY), and the arm reaches it: mixed joint by joint, the arms
                            # take the shortest way between the two and cut through her thighs
                            # and coat as she straightens.
                            to_hand = hand_way(arm, sd, own_hand[sd], sh_b.head + way * reach_l, k_h)
                            # The push eases in with the hang: a pose's own hand resting on her
                            # coat sits inside the capsule, and pushed out at once it would jump.
                            to_hand = to_hand.lerp(clear_of_body(arm, to_hand, float(hang["route"])), min(1.0, 3.0 * k_h))
                            to_hand = within_reach(arm, sd, to_hand, (own_hand[sd] - sh_b.head).length * (1.0 - k_h) + reach_l * k_h)
                            reach(arm, sd, to_hand, pole=swing_pole(arm, sd, to_hand, elbow_body(arm, sd), k_h, hang_pole[sd]),
                                  weight=k_h, memo=hang_memo[sd])
                        else:
                            reach(arm, sd, sh_b.head + way * reach_l, pole=elbow_body(arm, sd))
                        ANAT["on"] = was
                    if hang.get("route") is None:
                        for n in names:
                            pb_h = arm.pose.bones[n]
                            pb_h.matrix_basis = mix(hung_from[n], pb_h.matrix_basis.copy(), k_h)
                    bpy.context.view_layer.update()
                else:
                    for sd in ("L", "R"):
                        hang_memo[sd].clear()
                        hang_pole[sd].clear()
            if hands:
                pw = carried(hands["prop"], hands["bone"], rule_for(hands["prop"], hands["bone"])[0], t)
                shift = Vector()
                if slide_axis is not None:
                    # The grips slide along the part (a barrel's tube) towards the stretch nearest
                    # her shoulders, the same distance apart: a grip fixed where the carry held it
                    # goes out of reach once the barrel stands up on its plate.
                    axis, lo, hi = slide_axis[:3]
                    shoulders = arm.matrix_world @ ((arm.pose.bones["Shoulder_L"].head + arm.pose.bones["Shoulder_R"].head) / 2)
                    margin = 0.1 * (hi - lo)
                    near = min(max((pw.inverted() @ shoulders).dot(axis), lo + margin), hi - margin)
                    middle = sum(g.translation.dot(axis) for g, _ in grips.values()) / len(grips)
                    shift = axis * (near - middle) * ease(t, hands["slide"])
                for side, (grip, (until, release)) in grips.items():
                    hold = 1.0 - ease(t, (until, release))
                    if hold > 0.0:
                        goal = arm.matrix_world.inverted() @ pw @ Matrix.Translation(shift) @ grip
                        wrist = arm.pose.bones[f"Wrist_{side}"]
                        now = wrist.matrix.copy()
                        if "wrap" in hands:
                            # From the carry's grip into a hand closed round the part where that
                            # grip sits along it, so the wrist does not bend as the barrel turns.
                            axis, lo, hi, base, radius = slide_axis
                            to_arm = arm.matrix_world.inverted() @ pw
                            u = (Matrix.Translation(shift) @ grip).translation.dot(axis)
                            rod = (to_arm @ (base + axis * u), (to_arm.to_3x3() @ axis).normalized())
                            closed = ease(t, hands["wrap"])
                            reach(arm, side, hand_way(arm, side, now.translation, goal.translation, hold))
                            bpy.context.view_layer.update()
                            # The elbow swings from where the pose has it to the grip's aim with
                            # the grip, so the take starts and ends on the state's own arm.
                            held_at, aim = wrap_hand(arm, side, rod[0], rod[1], radius, memo=palms.setdefault(side, {}))
                            goal = Matrix.LocRotScale(goal.translation.lerp(held_at.translation, closed),
                                                      goal.to_quaternion().slerp(held_at.to_quaternion(), closed), goal.to_scale())
                        own = wrist.rotation_quaternion.copy()
                        target = hand_way(arm, side, now.translation, goal.translation, hold)
                        via = hands.get("via", {}).get(side)
                        if via is not None and t > until:
                            # Opt-in: letting go, the hand swings through a point ("via", [out, up,
                            # ahead] from her shoulder) on its way back to the pose, not straight.
                            u = 1.0 - hold
                            target = (goal.translation * (1.0 - u) ** 2 + elbow_body(arm, side, via) * 2.0 * (1.0 - u) * u
                                      + now.translation * u * u)
                        pole = swing_pole(arm, side, target, aim, closed * hold, palms.setdefault(side, {})) if "wrap" in hands else None
                        if pole is None and hands.get("elbow_out"):
                            # Opt-in: the elbow down and out from her side while she holds and
                            # lets go, the upper arm rolled so the forearm folds the way the
                            # elbow folds at rest, so an arm nearly straight in the blended pose
                            # cannot bend backwards.
                            pole = elbow_aim(arm, side, hands["elbow_out"])
                        own_arm = {n: arm.pose.bones[f"{n}_{side}"].matrix_basis.copy() for n in ("Shoulder", "Elbow")}
                        reach(arm, side, target, pole=pole, hinge=bool(hands.get("elbow_out")))
                        if hands.get("elbow_out") and hold < 1.0 / 3.0:
                            # Back into the pose's own arm over the last third of letting go,
                            # so the rolled upper arm does not snap back as the hold ends.
                            for n, basis in own_arm.items():
                                bone = arm.pose.bones[f"{n}_{side}"]
                                bone.matrix_basis = mix(basis, bone.matrix_basis.copy(), 3.0 * hold)
                            bpy.context.view_layer.update()
                        settle_hand(wrist, own, goal.to_quaternion(), hold,
                                    palms.setdefault(side + "_turn", {}) if hands.get("keep_turn") else None)
                        if hands.get("fingers") == "from":
                            close_fingers(arm, side, a[mname]["basis"], hold)
            for pb in arm.pose.bones:
                key_basis(pb, pb.matrix_basis.copy(), f)
        if my_lifts:
            print(f"{name}: {mname} lifts a foot at " + ", ".join(f"{1 + l * span:.0f}" for l in sorted(my_lifts)))
        if part.get("coat"):
            print(f"{name}: {mname} coat follows her legs, turned up to {math.degrees(coat_turn):.0f} degrees")
        if twist_sign is not None:
            print(f"{name}: {mname} twists {'anticlockwise' if twist_sign > 0 else 'clockwise'} seen from above")
        print(f"{name}: {mname} through {len(keys)} keys, " + "; ".join(
            f"{t0:.2f}-{t1:.2f} " + (", ".join(f"{len(v)} steps {k}" for k, v in st.items()) or "no steps")
            for (t0, t1), st in segments) + (", twists" if twist else "") + (", hands on " + hands["bone"] if hands else ""))

    # The props, by world placement bone by bone, so each part of a prop can go its own way.
    for pname, obj in props.items():
        how = state.get("props", {}).get(pname, {})
        ANAT["easing"] = how.get("easing")
        saved_inverse = obj.matrix_parent_inverse.copy()
        obj.matrix_parent_inverse = Matrix.Identity(4)
        rules = {pb.name: rule_for(pname, pb.name) for pb in obj.pose.bones}
        order = sorted(obj.pose.bones, key=lambda pb: len(pb.bone.parent_recursive))
        rot_path = "rotation_quaternion" if obj.rotation_mode == "QUATERNION" else "rotation_euler"
        last = {pb.name: a[pname]["world"][pb.name] for pb in obj.pose.bones}
        phase = {}
        ride_splines = {}
        for pb_s in order:
            rule_s, _ = rules[pb_s.name]
            if not (rule_s.get("spline") and "phases" in rule_s):
                continue
            phs = rule_s["phases"]
            j = 0
            while j < len(phs):
                if not phs[j].get("ride"):
                    j += 1
                    continue
                key_cb = (phs[j]["carrier"], phs[j].get("bone", transition_carry_bone))
                j1 = j
                while (j1 + 1 < len(phs) and phs[j1 + 1].get("ride")
                       and (phs[j1 + 1]["carrier"], phs[j1 + 1].get("bone", transition_carry_bone)) == key_cb):
                    j1 += 1
                if j1 > j:
                    knots = []
                    for rj in range(j, j1 + 1):
                        rph = phs[rj]
                        beg = float(phs[rj - 1].get("until", 0.0)) if rj > 0 else 0.0
                        bl = float(rph.get("blend", 0.05))
                        unt = float(rph.get("until", 1.0))
                        t_arr = min(unt, beg + bl)
                        rd = rph["ride"]
                        rloc = Vector(rd["at"])
                        rq = Euler([math.radians(v) for v in rd["rot"]]).to_quaternion()
                        if rj == j:
                            knots.append((unt, rloc, rq, True))
                        elif unt - t_arr > 0.015:
                            knots.append((t_arr, rloc, rq, True))
                            knots.append((unt, rloc, rq, True))
                        else:
                            knots.append((t_arr, rloc, rq, False))
                    for rj in range(j, j1 + 1):
                        ride_splines[(pb_s.name, rj)] = knots
                j = j1 + 1
        spin_deg = {pb.name: 0.0 for pb in order}
        for f in range(1, length + 1):
            t = (f - 1) / span
            scene.frame_set(f)
            whole = mix(a[pname]["object"], b[pname]["object"], ease(t, how.get("window", (0.0, 1.0))))
            obj.matrix_world = whole
            obj.keyframe_insert("location", frame=f)
            obj.keyframe_insert(rot_path, frame=f)
            obj.keyframe_insert("scale", frame=f)
            poses = {}
            for pb in order:
                rule, owner = rules[pb.name]
                w0, w1 = a[pname]["world"][pb.name], b[pname]["world"][pb.name]
                hidden = False
                if rule.get("hide_between"):
                    world = w1 if f == length else w0
                    hidden = 1 < f < length
                elif "spins" in rule and pb.bone.parent is not None:
                    cur_dps = 0.0
                    for sp_w in rule["spins"]:
                        st_s = float(sp_w.get("from", 0.0))
                        en_s = float(sp_w.get("to", 1.0))
                        if st_s <= t <= en_s:
                            rmp = float(sp_w.get("ramp", 0.04))
                            gain = ease(t, (st_s, min(en_s, st_s + rmp))) if rmp > 0.0 else 1.0
                            if sp_w.get("ramp_out", 0.0) > 0.0:
                                gain *= 1.0 - ease(t, (max(st_s, en_s - float(sp_w["ramp_out"])), en_s))
                            cur_dps = float(sp_w["dps"]) * gain
                            break
                    if f > 1:
                        spin_deg[pb.name] += cur_dps / float(scene.render.fps)
                    p_now = whole @ poses[pb.bone.parent.name]
                    rest_rel = pb.bone.parent.matrix_local.inverted() @ pb.bone.matrix_local
                    world = p_now @ rest_rel @ Matrix.Rotation(math.radians(spin_deg[pb.name]), 4, rule.get("axis", "Y"))
                elif "phases" in rule:
                    phases = rule["phases"]
                    k = next((j for j, ph in enumerate(phases) if t <= ph.get("until", 2.0)), len(phases) - 1)

                    def phase_world(k):
                        ph = phases[k]
                        if ph.get("place") == "to":
                            return w1, False
                        if ph.get("place") == "from" or ph.get("hide"):
                            return w0, bool(ph.get("hide"))
                        begun = phases[k - 1].get("until", 0.0) if k > 0 else 0.0
                        end_t = float(ph.get("until", 1.0))
                        if ph.get("scale_in"):
                            s = ease(t, (begun, end_t))
                            l1, r1, k1 = w1.decompose()
                            drop = float(ph.get("drop", 0.0)) * (1.0 - s)
                            scl = 0.001 + 0.999 * s
                            return Matrix.LocRotScale(l1 + Vector((0.0, 0.0, drop)), r1, k1 * scl), s <= 0.002
                        if "hinge" in ph and pb.bone.parent is not None:
                            prev_ang = float(ph.get("from_hinge", 0.0))
                            for pj in range(k - 1, -1, -1):
                                if "hinge" in phases[pj]:
                                    prev_ang = float(phases[pj]["hinge"])
                                    break
                            tgt_ang = float(ph["hinge"])
                            bl = float(ph.get("blend", max(1e-4, end_t - begun)))
                            s = ease(t, (begun, min(end_t, begun + bl)))
                            ang = prev_ang + (tgt_ang - prev_ang) * s
                            p_now = whole @ poses[pb.bone.parent.name]
                            rest_rel = pb.bone.parent.matrix_local.inverted() @ pb.bone.matrix_local
                            return p_now @ rest_rel @ Matrix.Rotation(math.radians(ang), 4, ph.get("axis", "X")), False
                        if "world_path" in ph:
                            if owner is not None and pb.name != owner and pb.bone.parent is not None:
                                p_now = whole @ poses[pb.bone.parent.name]
                                rest_rel = pb.bone.parent.matrix_local.inverted() @ pb.bone.matrix_local
                                return p_now @ rest_rel, p_now.to_scale().length <= 0.005
                            if (pb.name, k, "start") not in phase:
                                phase[pb.name, k, "start"] = last[pb.name].translation.copy()
                                phase[pb.name, k, "start_q"] = last[pb.name].to_quaternion().copy()
                            pts = [Vector(p) for p in ph["world_path"]]
                            if ph.get("from_prev"):
                                pts = [phase[pb.name, k, "start"]] + pts
                            s = ease(t, (begun, end_t))
                            if len(pts) == 1:
                                pos = pts[0]
                            elif len(pts) == 2:
                                pos = pts[0].lerp(pts[1], s)
                            else:
                                pos = through(pts, s)
                            q0 = Euler([math.radians(v) for v in ph["rot"]], "XYZ").to_quaternion() if "rot" in ph else phase[pb.name, k, "start_q"]
                            q1 = Euler([math.radians(v) for v in ph["rot_to"]], "XYZ").to_quaternion() if "rot_to" in ph else q0
                            q1.make_compatible(q0)
                            sc0 = float(ph.get("scale", 1.0))
                            sc1 = float(ph.get("scale_to", sc0))
                            sc = sc0 + (sc1 - sc0) * s
                            return Matrix.LocRotScale(pos, q0.slerp(q1, s), Vector((sc, sc, sc))), sc <= 0.002
                        if ph.get("opens") and k > 0:
                            # From where the phase before would hold it to where the second state
                            # has it, over this phase: the bipod's legs swing open as it is set down.
                            before, _ = phase_world(k - 1)
                            return mix(before, w1, ease(t, (phases[k - 1].get("until", 0.0), ph.get("until", 1.0)))), False
                        carrier = members[ph["carrier"]]
                        c_now = carrier.matrix_world @ carrier.pose.bones[ph.get("bone", transition_carry_bone)].matrix
                        if ph.get("ride"):
                            # Onto her bone at a placement of its own ("at", "rot" degrees XYZ in the
                            # bone's frame, for the prop's reference bone: the rule's owner, else
                            # Prop or Weapon), blended from where the phase before left it over the
                            # phase's first "blend" share: a rifle slung on her back.
                            obj_bones = props[pname].data.bones
                            ref = owner or next((n for n in ("Prop", "Weapon") if n in obj_bones), obj_bones[0].name)
                            l_, q_, _ = c_now.decompose()
                            ref0 = a[pname]["world"][ref]
                            if (pb.name, k) in ride_splines:
                                s_loc, s_q = cardinal_ride(ride_splines[(pb.name, k)], t, float(rule.get("tension", 0.45)))
                                return (Matrix.Translation(l_) @ q_.to_matrix().to_4x4()
                                        @ Matrix.LocRotScale(s_loc, s_q, ref0.to_scale())
                                        @ ref0.inverted() @ w0), False
                            ride = ph["ride"]
                            placed = (Matrix.Translation(l_) @ q_.to_matrix().to_4x4()
                                      @ Matrix.LocRotScale(Vector(ride["at"]), Euler([math.radians(v) for v in ride["rot"]]).to_quaternion(), ref0.to_scale())
                                      @ ref0.inverted() @ w0)
                            if (pb.name, k) not in phase:
                                phase[pb.name, k] = last[pb.name]
                            return mix(phase[pb.name, k], placed, ease(t, (begun, begun + float(ph.get("blend", 0.05))))), False
                        if ph.get("upright"):
                            # The part goes whole, in its first state's shape, its owning bone's
                            # head on the carrier's bone (and "lift" metres up), turned as the
                            # second state stands it: the folded bipod upright in the loader's hand.
                            own0, own1 = a[pname]["world"][owner], b[pname]["world"][owner]
                            at = Matrix.LocRotScale(c_now.translation + Vector((0.0, 0.0, float(ph.get("lift", 0.0)))),
                                                    own1.to_quaternion(), own0.to_scale())
                            return at @ own0.inverted() @ w0, False
                        if (pb.name, k) not in phase:
                            phase[pb.name, k] = c_now.inverted() @ last[pb.name]
                        return c_now @ phase[pb.name, k], False

                    world, hidden = phase_world(k)
                else:
                    world = carried(pname, pb.name, rule, t)
                last[pb.name] = world
                poses[pb.name] = whole.inverted_safe() @ world
                parent = pb.bone.parent
                key_basis(pb, basis_of(pb, poses[pb.name], poses[parent.name] if parent else None), f, hidden)
        obj.matrix_parent_inverse = saved_inverse
        ANAT["easing"] = None
        print(f"{name}: {pname} placed bone by bone, own rules for {sorted(how.get('bones', {}))}")

    # Hands that take hold of a prop once it is placed: a pass over the baked props, which bends
    # each arm to its point on the prop and keys the arm again (the loader's hands on the
    # bipod's legs as they swing open).
    pose_samples = extra
    for mname, arm in members.items():
        mpart = state.get("crew", {}).get(mname, {})
        grabs = mpart.get("grab")
        ANAT["on"] = bool(mpart.get("anatomy"))
        ANAT["easing"] = mpart.get("easing")
        # Carried across consecutive grabs on the same hand (such as a slide_to regrip) so the
        # elbow continues seamlessly instead of resetting its memo at the hand-off.
        side_memos = {}
        # A list of grabs takes hold of one part after another (the tripod, then the drum). A
        # member with no grab still goes on to her "flat_hands" below.
        for grab in (grabs if isinstance(grabs, list) else [grabs] if grabs else []):
            obj = props[grab["prop"]]
            points = {}
            for side, hold in grab["hands"].items():
                if isinstance(hold, dict):
                    # A grip given outright in the prop's space at rest, as a carry's grips are,
                    # for a part that is no rod (a drum's narrow sides).
                    points[side] = (hold["bone"], hold, None, None)
                    continue
                bone, share = hold
                axis, lo, hi, base, radius = part_axis(obj, bone)
                # The share runs from the end at the bone's head (a bipod leg's hinge).
                top, foot = (lo, hi) if abs(lo) < abs(hi) else (hi, lo)
                points[side] = (bone, base + axis * (top + float(share) * (foot - top)), axis, radius)
            chain = [f"{n}_{sd}" for sd in grab["hands"] for n in ("Shoulder", "Elbow", "Wrist")]
            if ANAT["on"]:
                # The shoulder blade and the twist bones move with an anatomical reach.
                chain += [f"{n}_{sd}" for sd in grab["hands"] for n in ("Scapula", "ShoulderPart1", "ElbowPart1")
                          if f"{n}_{sd}" in arm.pose.bones]
            palms, extra = {}, set()
            worst = 0.0
            active_frames = [f for f in range(1, length + 1) if window_weight(grab["window"], (f - 1) / span) > 0.0]
            if ANAT["on"] and active_frames:
                f_first = active_frames[0]
                for side in points:
                    prev_end, prev_memo = side_memos.get(side, (-999, None))
                    if prev_memo is not None and f_first <= prev_end + 2:
                        carried_memo = dict(prev_memo)
                        carried_memo.pop("release", None)
                        palms[side + "_elbow"] = carried_memo
            # For anatomical dict-grip grabs, record the pre-grab arm bases and the solved chest-
            # frame elbow directions so a symmetric zero-phase filter can smooth pole jitter
            # without introducing lag or moving the wrist off target.
            smooth_rec = {side: [] for side, p_ in points.items() if ANAT["on"] and isinstance(p_[1], dict)}
            for f in active_frames:
                t = (f - 1) / span
                k = window_weight(grab["window"], t)
                scene.frame_set(f)
                for side, (bone, local, axis, radius) in points.items():
                    to_arm = arm.matrix_world.inverted() @ obj.matrix_world @ obj.pose.bones[bone].matrix
                    wrist = arm.pose.bones[f"Wrist_{side}"]
                    now = wrist.matrix.copy()
                    # Opt-in "elbow_out" ("body" or [out, up, ahead] from her shoulder) aims the
                    # elbow from her body, for a reach the default down-and-out aim folds wrong
                    # (across her chest to the other shoulder).
                    pole = elbow_aim(arm, side, grab["elbow_out"]) if "elbow_out" in grab else elbow_out(arm, side)
                    if "elbow_out" in grab:
                        palms.setdefault(side, {})["unwrap"] = True
                    if isinstance(local, dict):
                        side_chain = [f"{n}_{side}" for n in ("Scapula", "Shoulder", "ShoulderPart1", "Elbow", "ElbowPart1", "Wrist")
                                      if f"{n}_{side}" in arm.pose.bones]
                        base_arm = {n: arm.pose.bones[n].matrix_basis.copy() for n in side_chain} if side in smooth_rec else None
                        rest = to_arm @ obj.data.bones[bone].matrix_local.inverted()
                        turn = rest.to_3x3().normalized()
                        goal = Matrix.LocRotScale(rest @ Vector(local["at"]), hand_turn(arm, side, turn @ Vector(local["fingers"]),
                                                  palm=turn @ Vector(local["palm"])), wrist.matrix.to_scale())
                        held = k
                        if "slide_to" in grab and t > grab["window"][-2]:
                            # Opt-in "slide_to" (another grip on the same part): letting go, the
                            # hand slides along the part to that grip, a regrip the next grab takes
                            # over there, instead of going back towards the pose's own hand.
                            other = grab["slide_to"]
                            to = Matrix.LocRotScale(rest @ Vector(other["at"]), hand_turn(arm, side, turn @ Vector(other["fingers"]),
                                                    palm=turn @ Vector(other["palm"])), wrist.matrix.to_scale())
                            q0, q1 = to.to_quaternion(), goal.to_quaternion()
                            q1.make_compatible(q0)
                            place = to.translation.lerp(goal.translation, k)
                            if grab.get("slide_lift"):
                                # Opt-in "slide_lift": a scalar lifts back-of-hand first by that
                                # many metres half-way along, or a [out, up, ahead] vector in her
                                # body frame (as elbow_body) arcs the hand clear of the prop.
                                sl = grab["slide_lift"]
                                if isinstance(sl, (list, tuple)):
                                    lift_v = elbow_body(arm, side, sl) - arm.pose.bones[f"Shoulder_{side}"].head
                                else:
                                    back = -(q0.slerp(q1, k).to_matrix() @ (arm.data.bones[f"Wrist_{side}"].matrix_local.to_3x3().inverted() @ rest_palm(arm, side)))
                                    lift_v = back.normalized() * float(sl)
                                place = place + lift_v * math.sin(math.pi * k)
                            goal = Matrix.LocRotScale(place, q0.slerp(q1, k), goal.to_scale())
                            held = 1.0
                        own = wrist.rotation_quaternion.copy()
                        target = reach_path(arm, side, now.translation, goal.translation, held, grab, t)
                        aim = rest @ Vector(local["pole"]) if "pole" in local else pole
                        # The elbow's aim comes and goes with the grab, swung round the arm.
                        el_memo = palms.setdefault(side + "_elbow", {})
                        reach(arm, side, target, pole=swing_pole(arm, side, target, aim, held, palms.setdefault(side, {})),
                              hinge="elbow_out" in grab, hand=goal.to_quaternion(), weight=held, memo=el_memo,
                              elbow_clear=float(grab.get("elbow_clear", 0.0)))
                        if side in smooth_rec and "elbow" in el_memo:
                            smooth_rec[side].append((f, base_arm, target.copy(), goal.to_quaternion().copy(), own.copy(), held, k, el_memo["elbow"].copy()))
                        # Opt-in "wrist_limit" (degrees, 45): how far the hand may bend off its
                        # forearm to meet the grip, a wrist guiding a prop round her side.
                        settle_hand(wrist, own, goal.to_quaternion(), held,
                                    palms.setdefault(side + "_turn", {}) if grab.get("keep_turn") else None,
                                    float(grab.get("wrist_limit", 45.0)))
                        if isinstance(grab.get("fingers"), list):
                            extra.update(close_fingers(arm, side, pose_samples[tuple(grab["fingers"])][mname]["basis"], held))
                        if "flat" in local:
                            # Into the flat hand as the grab takes hold, from the pose's own fingers.
                            hand = arm.pose.bones[f"Wrist_{side}"].children_recursive
                            own_fingers = {pb.name: pb.matrix_basis.copy() for pb in hand}
                            extra.update(flat_fingers(arm, side, float(local["flat"])))
                            for pb in hand:
                                pb.matrix_basis = mix(own_fingers[pb.name], pb.matrix_basis.copy(), k)
                            bpy.context.view_layer.update()
                        if k >= 1.0:
                            worst = max(worst, (arm.pose.bones[f"Wrist_{side}"].head - goal.translation).length * arm.matrix_world.to_scale().x)
                        continue
                    goal, aim = wrap_hand(arm, side, to_arm @ local, (to_arm.to_3x3() @ axis).normalized(), radius, pole, palms.setdefault(side, {}))
                    own = wrist.rotation_quaternion.copy()
                    target = reach_path(arm, side, now.translation, goal.translation, k, grab, t)
                    # The elbow's aim comes and goes with the grab, swung round the arm. With
                    # "elbow_out" the upper arm rolls so the forearm folds the way the elbow folds.
                    reach(arm, side, target, pole=swing_pole(arm, side, target, aim, k, palms[side]),
                          hinge="elbow_out" in grab, weight=k, memo=palms.setdefault(side + "_elbow", {}) if ANAT["on"] else None,
                          elbow_clear=float(grab.get("elbow_clear", 0.0)))
                    settle_hand(wrist, own, goal.to_quaternion(), k,
                                    palms.setdefault(side + "_turn", {}) if grab.get("keep_turn") else None)
                    if grab.get("fingers") == "from":
                        extra.update(close_fingers(arm, side, a[mname]["basis"], k))
                    elif isinstance(grab.get("fingers"), list):
                        # Opt-in: closed as another pose closes them ([<state>, <frame>]), for a
                        # hand the first state holds open.
                        extra.update(close_fingers(arm, side, pose_samples[tuple(grab["fingers"])][mname]["basis"], k))
                    if k >= 1.0:
                        worst = max(worst, (arm.pose.bones[f"Wrist_{side}"].head - goal.translation).length * arm.matrix_world.to_scale().x)
                for bone in chain + sorted(extra):
                    key_basis(arm.pose.bones[bone], arm.pose.bones[bone].matrix_basis.copy(), f)
            # Zero-phase symmetric smoothing of solved elbow directions across interior frames of a
            # dict-grip grab, keeping endpoints pinned and re-solving with wrist exact on target.
            for side, recs in smooth_rec.items():
                if len(recs) < 5:
                    continue
                dirs = [r[7] for r in recs]
                kern = (0.15, 0.2, 0.3, 0.2, 0.15)
                for _ in range(2):
                    nxt = [dirs[0]]
                    for idx in range(1, len(dirs) - 1):
                        acc = Vector((0.0, 0.0, 0.0))
                        for off, wt in zip((-2, -1, 0, 1, 2), kern):
                            j = max(0, min(len(dirs) - 1, idx + off))
                            acc += dirs[j] * wt
                        nxt.append(acc.normalized() if acc.length > 1e-6 else dirs[idx])
                    nxt.append(dirs[-1])
                    dirs = nxt
                side_chain = [f"{n}_{side}" for n in ("Scapula", "Shoulder", "ShoulderPart1", "Elbow", "ElbowPart1", "Wrist")
                              if f"{n}_{side}" in arm.pose.bones]
                turn_memo = {} if grab.get("keep_turn") else None
                for idx in range(1, len(recs) - 1):
                    f, base_arm, target, goal_q, own, held, k_fr, _ = recs[idx]
                    scene.frame_set(f)
                    for n, bm in base_arm.items():
                        arm.pose.bones[n].matrix_basis = bm.copy()
                    bpy.context.view_layer.update()
                    sh_h = arm.pose.bones[f"Shoulder_{side}"].head.copy()
                    chest = from_rest(arm, "Chest_M")
                    pole_sm = sh_h + (chest @ dirs[idx]) * 0.25
                    reach(arm, side, target, pole=pole_sm, hinge="elbow_out" in grab, hand=goal_q, weight=held, pole_lock=True)
                    settle_hand(arm.pose.bones[f"Wrist_{side}"], own, goal_q, held, turn_memo, float(grab.get("wrist_limit", 45.0)))
                    for bone in side_chain:
                        key_basis(arm.pose.bones[bone], arm.pose.bones[bone].matrix_basis.copy(), f)
                if side + "_elbow" in palms:
                    palms[side + "_elbow"]["elbow"] = dirs[-1].copy()
            if ANAT["on"] and active_frames:
                for side in points:
                    if side + "_elbow" in palms and "elbow" in palms[side + "_elbow"]:
                        side_memos[side] = (active_frames[-1], dict(palms[side + "_elbow"]))
            print(f"{name}: {mname} takes hold of {grab['prop']} at {sorted((sd, h['bone'] if isinstance(h, dict) else h) for sd, h in grab['hands'].items())}, worst miss {worst:.3f} m")
        # Her hands laid flat over a window, after any grab has set the arms, for palms pressed on
        # a flat face rather than closed round a part.
        fh = mpart.get("flat_hands")
        if fh:
            for f in range(1, length + 1):
                t = (f - 1) / max(1, length - 1)
                k = window_weight(fh["window"], t)
                if k <= 0.0:
                    continue
                scene.frame_set(f)
                for side in fh.get("sides", ("L", "R")):
                    hand = arm.pose.bones[f"Wrist_{side}"].children_recursive
                    own_f = {pb.name: pb.matrix_basis.copy() for pb in hand}
                    flat_fingers(arm, side, float(fh.get("degrees", 12.0)))
                    for pb in hand:
                        key_basis(pb, mix(own_f[pb.name], pb.matrix_basis.copy(), k), f)
    ANAT["on"] = False
    ANAT["easing"] = None

    # Opt-in post-solve zero-phase Gaussian quaternion SLERP smoothing on safe channels and free
    # arm frames: irons out solver micro-kinks while keeping planted feet, prop grips and endpoints
    # untouched.
    for mname, arm in members.items():
        mpart = state.get("crew", {}).get(mname, {})
        sm = mpart.get("smooth")
        if not sm:
            continue
        sm_cfg = sm if isinstance(sm, dict) else {}
        sig = float(sm_cfg.get("sigma", 1.2))
        rad = int(sm_cfg.get("radius", 3))
        end_w = [max(0.0, min(1.0, (f_ - 1) / 8.0, (length - f_) / 8.0)) for f_ in range(1, length + 1)]
        # Compute per-arm free weights (0 during active hands/grab holds) so smoothing never
        # shifts a wrist off a held prop.
        mh = mpart.get("hands")
        mg = mpart.get("grab")
        mg_list = (mg if isinstance(mg, list) else [mg]) if mg else []
        side_free = {}
        for sd_s in ("L", "R"):
            free_w = list(end_w)
            for f_ in range(1, length + 1):
                tf = (f_ - 1) / span
                locked = 0.0
                if mh:
                    msides = mh.get("sides", {"L": None, "R": None})
                    if sd_s in msides:
                        sp_h = msides[sd_s] if isinstance(msides, dict) and msides[sd_s] else (mh["until"], mh["release"])
                        if tf <= sp_h[1]:
                            locked = max(locked, 1.0 - ease(tf, (sp_h[0], sp_h[1])))
                for gr in mg_list:
                    if sd_s in gr.get("hands", {}):
                        locked = max(locked, window_weight(gr["window"], tf))
                free_w[f_ - 1] *= max(0.0, 1.0 - min(1.0, 2.5 * locked))
            side_free[sd_s] = free_w
        torso_w = [min(side_free["L"][idx], side_free["R"][idx]) for idx in range(length)]
        bw = {}
        for bn in ("Neck_M", "Head_M", "HipPart1_L", "HipPart1_R", "KneePart1_L", "KneePart1_R"):
            if bn in arm.pose.bones:
                bw[bn] = end_w
        for pb_s in arm.pose.bones:
            if pb_s.name.startswith("Cloth_"):
                bw[pb_s.name] = end_w
        for bn in ("Spine1_M", "Spine2_M", "Chest_M"):
            if bn in arm.pose.bones:
                bw[bn] = torso_w
        for sd_s in ("L", "R"):
            for bn in (f"Scapula_{sd_s}", f"Shoulder_{sd_s}", f"ShoulderPart1_{sd_s}",
                       f"Elbow_{sd_s}", f"ElbowPart1_{sd_s}", f"Wrist_{sd_s}"):
                if bn in arm.pose.bones:
                    bw[bn] = side_free[sd_s]
        smooth_action_quats(arm, length, bw, sigma=sig, radius=rad)
        print(f"{name}: {mname} smoothed {len(bw)} bone tracks (sigma={sig}, radius={rad})")

    if spec.get("preview"):
        preview(name, length)
    keep(name, length)
    export(name, length)


def along(path, t):
    """How far along its way a prop is at <t>, from [<share of the take>, <share of the way>]
    points, eased between each pair: the barrel lowered and held, then set down."""
    if t <= path[0][0]:
        return float(path[0][1])
    for (t0, s0), (t1, s1) in zip(path, path[1:]):
        if t <= t1:
            return s0 + (s1 - s0) * ease(t, (t0, t1))
    return float(path[-1][1])


def glide(x, accel):
    """How far along a walk she is at <x> (both shares), her speed rising evenly over the first
    <accel> of it, steady, then falling evenly over the last <accel>."""
    x = max(0.0, min(1.0, x))
    top = 1.0 / (1.0 - accel)
    if x < accel:
        return top * x * x / (2.0 * accel)
    if x < 1.0 - accel:
        return top * (accel / 2.0 + x - accel)
    return 1.0 - top * (1.0 - x) ** 2 / (2.0 * accel)


def window_weight(window, t):
    """A weight over a window of shares: two rise and settle again, four rise over the first two,
    hold, and fall over the last two."""
    if len(window) == 4:
        return ease(t, window[:2]) * (1.0 - ease(t, window[2:]))
    return 0.0 if t <= window[0] or t >= window[1] else math.sin(math.pi * (t - window[0]) / (window[1] - window[0]))


def part_axis(obj, bone):
    """The long axis of a prop's part in its bone's own frame, read off the vertices weighted to
    the bone at rest (a GFL2 bone need not run along its part), how far the part reaches along
    it each way, a point its axis passes through and its radius: (axis, low, high, base,
    radius)."""
    data = obj.data.bones[bone]
    to_bone = data.matrix_local.inverted()
    pts = []
    for mesh in (o for o in obj.children_recursive if o.type == "MESH"):
        group = mesh.vertex_groups.get(bone)
        if group is None:
            continue
        rel = obj.matrix_world.inverted() @ mesh.matrix_world
        pts += [to_bone @ (rel @ v.co) for v in mesh.data.vertices
                if v.groups and max(v.groups, key=lambda g: g.weight).group == group.index]
    centre = sum(pts, Vector()) / len(pts)
    end = max(pts, key=lambda p: (p - centre).length)
    other = max(pts, key=lambda p: (p - end).length)
    axis = (other - end).normalized()
    along = [p.dot(axis) for p in pts]
    base = centre - axis * centre.dot(axis)
    radius = sorted((p - base - axis * p.dot(axis)).length for p in pts)[len(pts) // 2]
    return axis, min(along), max(along), base, radius


def swing_pole(arm, side, target, aim, weight, memo):
    """The point an arm's elbow bends towards: its bend direction swung about the line from
    shoulder to hand, <weight> of the way from where the pose's elbow is to the side of <aim>.
    A point slid straight between the two can cross that line, where the bend is undecided and
    the elbow turns over. The way round is chosen once (kept in <memo>) for when the two sides
    are near opposite."""
    shoulder = arm.pose.bones[f"Shoulder_{side}"].head
    elbow = arm.pose.bones[f"Elbow_{side}"].head
    line = (target - shoulder).normalized()

    def across(p):
        v = p - shoulder
        return (v - line * v.dot(line)).normalized()

    if aim is None or weight <= 0.0:
        return None
    a, b = across(elbow), across(aim)
    angle = math.atan2(line.dot(a.cross(b)), a.dot(b))
    if "sense" not in memo:
        memo["sense"] = 1.0 if angle >= 0 else -1.0
    if abs(angle) > math.radians(150) and angle * memo["sense"] < 0:
        angle += memo["sense"] * 2.0 * math.pi
    if memo.get("unwrap"):
        # Opt-in: the swing carried on from the frame before, so an aim near opposite the pose's
        # elbow cannot flip it to the other side as the angle crosses the threshold above.
        if "last" in memo:
            angle = memo["last"] + wrap_angle(angle - memo["last"])
        memo["last"] = angle
    d = Quaternion(line, angle * weight) @ a
    return shoulder + line * (elbow - shoulder).dot(line) + d * 0.3


def close_fingers(arm, side, basis, weight):
    """Turn a hand's fingers <weight> of the way to their bases in <basis> (a pose's, where the
    hand is closed round something), so a hand holding a part grips it."""
    hand = arm.pose.bones[f"Wrist_{side}"]
    for pb in hand.children_recursive:
        pb.matrix_basis = mix(pb.matrix_basis.copy(), basis[pb.name], weight)
    bpy.context.view_layer.update()
    return [pb.name for pb in hand.children_recursive]


def flat_fingers(arm, side, bend):
    """Lay a hand's four fingers straight and side by side, bent <bend> degrees at the knuckles
    towards the palm, with the thumb as the rig rests it along the palm: a palm pressed on a box's
    narrow side with the fingers over its edge onto the broad face."""
    hand = arm.pose.bones[f"Wrist_{side}"]
    for pb in hand.children_recursive:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()
    pbs = arm.pose.bones
    palm = (hand.matrix.to_3x3().normalized() @ arm.data.bones[hand.name].matrix_local.to_3x3().inverted() @ rest_palm(arm, side)).normalized()
    in_plane = lambda v: (v - palm * palm.dot(v)).normalized()
    line = in_plane(pbs[f"MiddleFinger2_{side}"].head - pbs[f"MiddleFinger1_{side}"].head)
    across = in_plane(pbs[f"IndexFinger1_{side}"].head - pbs[f"PinkyFinger1_{side}"].head)
    q = Quaternion(across, math.radians(bend))
    if (q @ line).dot(palm) < 0:
        q = Quaternion(across, -math.radians(bend))
    for n in ("IndexFinger", "MiddleFinger", "RingFinger", "PinkyFinger"):
        pb = pbs[f"{n}1_{side}"]
        # Side by side first: each finger turned in the palm's plane onto the middle finger's line.
        d = in_plane(pbs[f"{n}2_{side}"].head - pb.head)
        turn_about(pb, d.rotation_difference(line), pb.head.copy())
        turn_about(pb, q, pb.head.copy())
    return [pb.name for pb in hand.children_recursive]


def settle_hand(wrist, own, turn, weight, memo=None, limit=45.0):
    """Turn a wrist <weight> of the way from its own basis (<own>, the pose's hand on its forearm)
    to the armature-space <turn>, blended on the forearm: the pose's hand and a grip can face
    near opposite ways in armature space, where a blend there flips its way round mid-way. The
    hand bends at most <limit> degrees off its forearm. With <memo> (a dict kept from frame to
    frame, which a spec asks for with "keep_turn") a turn of more than a quarter keeps going round
    the way it went the frame before: the shortest way flips over where the hand and the grip come
    half a turn apart. With anatomy the hand turns as anat_hand turns it, which takes neither
    <memo> nor <limit>, so build_transition refuses "keep_turn" and "wrist_limit" there."""
    if ANAT["on"]:
        anat_hand(wrist, turn, weight)
        return
    wrist.matrix = Matrix.LocRotScale(wrist.matrix.translation, turn, wrist.matrix.to_scale())
    bpy.context.view_layer.update()
    held = wrist.rotation_quaternion.copy()
    held.make_compatible(own)
    if memo is None:
        wrist.rotation_quaternion = own.slerp(held, weight)
    else:
        axis, angle = (own.inverted() @ held).to_axis_angle()
        if angle > 0.5 * math.pi and "axis" in memo and axis.dot(memo["axis"]) < 0.0:
            axis, angle = -axis, 2.0 * math.pi - angle
        memo["axis"] = axis.copy()
        wrist.rotation_quaternion = own @ Quaternion(axis, angle * weight)
    bpy.context.view_layer.update()
    # The hand bends at most <limit> degrees off its forearm, measured from the forearm's line to the
    # line from the wrist to the middle knuckle: a rod lying along the forearm would bend it
    # further to close on it. Only the bend is taken back, about the axis square to both lines.
    arm, side = wrist.id_data, wrist.name.rsplit("_", 1)[1]
    fore = wrist.head - arm.pose.bones[f"Elbow_{side}"].head
    hand = arm.pose.bones[f"MiddleFinger1_{side}"].head - wrist.head
    over = fore.angle(hand) - math.radians(limit)
    if over > 0.0:
        turn_about(wrist, Quaternion(hand.cross(fore).normalized(), over), wrist.head.copy())


def elbow_out(arm, side):
    """A point down and out from her side for an elbow to bend towards, so a hand reaching for a
    part brings its forearm to it from outside her body: an elbow aimed from the part back to
    her shoulder ends up in her chest when the part is in front of her."""
    other = "R" if side == "L" else "L"
    out = (arm.pose.bones[f"Hip_{side}"].head - arm.pose.bones[f"Hip_{other}"].head).normalized()
    down = -(arm.matrix_world.inverted().to_3x3() @ Vector((0, 0, 1))).normalized()
    return arm.pose.bones[f"Elbow_{side}"].head + down * 0.25 + out * 0.2


def elbow_body(arm, side, offset=(0.25, -0.3, -0.12)):
    """A point for an elbow to bend towards, <offset> metres (out to her side, up, ahead) from her
    shoulder in her own facing: out, down and a little behind by default. Set from the shoulder
    rather than from where the elbow already is, so a pose whose elbow points forward does not keep
    it there (an arm then reads as bent backwards), and a reach across her body can aim it ahead."""
    other = "R" if side == "L" else "L"
    up = (arm.matrix_world.inverted().to_3x3() @ Vector((0, 0, 1))).normalized()
    out = (arm.pose.bones[f"Hip_{side}"].head - arm.pose.bones[f"Hip_{other}"].head).normalized()
    ahead = facing_of(arm, up)
    o = [float(v) for v in offset]
    return arm.pose.bones[f"Shoulder_{side}"].head + out * o[0] + up * o[1] + ahead * o[2]


# Her body as capsules round its bones (armature space), for keeping a hand's way clear of it:
# the trunk from hips to neck, each thigh with the coat round it (about 0.16 m from the thigh's
# line down to the knee, measured off Blanc's mesh), and each shin.
BODY = [("Root_M", "Neck_M", 0.16), ("Hip_L", "Knee_L", 0.17), ("Hip_R", "Knee_R", 0.17),
        ("Knee_L", "Ankle_L", 0.06), ("Knee_R", "Ankle_R", 0.06)]


def clear_of_body(arm, p, margin):
    """<p> pushed straight out of her body (BODY) until it is <margin> metres clear of every
    capsule, a few rounds since a push out of one can go into the next."""
    pb = arm.pose.bones
    p = p.copy()
    for _ in range(4):
        moved = False
        for top, end, radius in BODY:
            a, b = pb[top].head, pb[end].head
            ab = b - a
            u = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.length_squared, 1e-9)))
            near = a + ab * u
            off = p - near
            need = radius + margin
            if off.length < need:
                way = off.normalized() if off.length > 1e-6 else ab.orthogonal().normalized()
                p = near + way * need
                moved = True
        if not moved:
            break
    return p


def hand_way(arm, side, start, goal, k):
    """Where a hand is <k> of the way from <start> to <goal>. With anatomy it swings round the
    shoulder (its way from the shoulder turning, its distance from it changing), as an arm moves,
    not straight through her. Without, straight."""
    if ANAT["on"]:
        sh = arm.pose.bones[f"Shoulder_{side}"].head
        v0, v1 = start - sh, goal - sh
        if v0.length > 1e-6 and v1.length > 1e-6:
            turn_v = v0.normalized().rotation_difference(v1.normalized())
            way = Quaternion().slerp(turn_v, k) @ v0.normalized()
            return sh + way * (v0.length + (v1.length - v0.length) * k)
    return start.lerp(goal, k)


def reach_path(arm, side, start, goal, k, grab, t):
    """Where a grabbing hand is <k> of the way from <start> to <goal>: as hand_way, or with opt-in
    "via" ([out, up, ahead] metres from her shoulder, as elbow_body) through that point while the
    grab rises, so a hand going to the far shoulder passes in front of her chest, not through it.
    A list of such points takes the hand through each of them in turn on one smooth way, for a reach
    a single bend still cuts through her (up her front and over the far shoulder)."""
    via = grab.get("via")
    if via is None or t > grab["window"][1]:
        p = hand_way(arm, side, start, goal, k)
    elif isinstance(via[0], (list, tuple)):
        p = through([start] + [elbow_body(arm, side, v) for v in via] + [goal], k)
    else:
        b = elbow_body(arm, side, via)
        p = start * (1.0 - k) ** 2 + b * 2.0 * (1.0 - k) * k + goal * k * k
    if grab.get("clear") is not None and 0.0 < k < 1.0:
        # Opt-in "clear" (metres): on its way the hand keeps that far out of her body (BODY), fully
        # from a quarter of the way to three quarters, so the grip at either end is kept as it is.
        out = clear_of_body(arm, p, float(grab["clear"]))
        p = p.lerp(out, min(1.0, 4.0 * k * (1.0 - k)))
    if ANAT["on"]:
        p = within_reach(arm, side, p, (start - arm.pose.bones[f"Shoulder_{side}"].head).length * (1.0 - k)
                         + (goal - arm.pose.bones[f"Shoulder_{side}"].head).length * k)
    return p


def within_reach(arm, side, p, ends=0.0):
    """<p> brought in to nine tenths of the arm's reach from its shoulder, or to <ends> where the
    way's own ends lie further out: a way past it locks the arm straight on the way and snaps the
    elbow back after (a push out of her body can take a hand there)."""
    sh = arm.pose.bones[f"Shoulder_{side}"]
    el, wr = arm.pose.bones[f"Elbow_{side}"], arm.pose.bones[f"Wrist_{side}"]
    full = (el.head - sh.head).length + (wr.head - el.head).length
    cap = max(0.9 * full, ends)
    if (p - sh.head).length > cap:
        p = sh.head + (p - sh.head).normalized() * cap
    return p


def through(pts, k):
    """The point <k> of the way along a Catmull-Rom curve through <pts>, each span given a share
    of the way as long as it is, so the hand keeps an even pace."""
    lengths = [(b - a).length for a, b in zip(pts, pts[1:])]
    total = sum(lengths) or 1.0
    s = max(0.0, min(1.0, k)) * total
    j = 0
    while j < len(lengths) - 1 and s > lengths[j]:
        s -= lengths[j]
        j += 1
    u = s / lengths[j] if lengths[j] > 1e-9 else 0.0
    p0, p1, p2 = pts[max(j - 1, 0)], pts[j], pts[j + 1]
    p3 = pts[min(j + 2, len(pts) - 1)]
    return 0.5 * (2.0 * p1 + (p2 - p0) * u + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * u * u
                  + (3.0 * p1 - p0 - 3.0 * p2 + p3) * u * u * u)


def elbow_aim(arm, side, how):
    """The elbow aim an "elbow_out" option names: "body" (elbow_body's default), a list of
    elbow_body offsets, or anything else for elbow_out."""
    if how == "body":
        return elbow_body(arm, side)
    if isinstance(how, list):
        return elbow_body(arm, side, how)
    return elbow_out(arm, side)


def thigh_lines(arm):
    """Each thigh's line (hip to knee) in the pelvis's frame, from the blended pose."""
    pelvis = arm.pose.bones["Root_M"].matrix.to_3x3().inverted()
    return {sd: (pelvis @ (arm.pose.bones[f"Knee_{sd}"].head - arm.pose.bones[f"Hip_{sd}"].head)).normalized() for sd in ("L", "R")}


def follow_thighs(arm, before):
    """Turn the coat's chains with how far the legs moved off the blended pose's thighs (stepping,
    kneeling, the hips sinking), in the pelvis's frame: the coat is blended with the pose's
    thighs, so legs the IK moves otherwise go through it. A chain takes a share of its thigh's
    turn by its position (the spec's "coat"), as swing_coat shares a donor thigh's swing. Returns
    the largest turn."""
    pelvis = arm.pose.bones["Root_M"].matrix.to_3x3()
    rest_pelvis = arm.data.bones["Root_M"].matrix_local.to_3x3()
    forward = (pelvis @ rest_pelvis.inverted() @ Vector((0, 0, 1))).normalized()
    largest = 0.0
    for side, chains in coat["chains"].items():
        now = (pelvis.inverted() @ (arm.pose.bones[f"Knee_{side}"].head - arm.pose.bones[f"Hip_{side}"].head)).normalized()
        turn_local = before[side].rotation_difference(now)
        largest = max(largest, turn_local.angle)
        turn = pelvis.to_quaternion() @ turn_local @ pelvis.to_quaternion().inverted()
        ahead = (pelvis @ (now - before[side])).dot(forward) > 0
        for chain, where in chains:
            pb = arm.pose.bones.get(chain)
            if pb is None:
                continue
            turn_about(pb, Quaternion().slerp(turn, coat["follow"][where][0 if ahead else 1]), pb.head.copy())
    return largest


def knee_aim(arm, side, target, metres, memo=None, toes=None, pose=1.0, toes_weight=1.0):
    """The point a leg's knee bends towards, for a foot going to <target>: the pose's own knee
    where it stands forward of the line from hip to foot (a bent leg, a kneel, which keep their
    pose), turning to straight ahead as it comes back to the line or behind it, where it gives no
    side to bend to (a straight leg) or the wrong one (a pose blended between two stances), and
    the knee would flip over. Forward by 5 cm or more is the pose's knee alone. With <toes> (the
    way the foot points, armature space) straight ahead lies mostly the way the foot points: the
    knee hinges over the foot, and a foot turned off her hips (planted while she turns, or
    pivoting on its ball) turns the knee with it rather than twisting under a knee kept to the
    hips. <pose> (0 to 1) is how far the pose's knee counts at all: a walking leg whose foot is
    far from where the pose has it (behind her, out to the side) takes a pose knee that lies off
    to the side of its line, so a walk counts it only as she settles into her end pose."""
    hip = arm.pose.bones[f"Hip_{side}"].head
    knee = arm.pose.bones[f"Knee_{side}"].head
    line = (target - hip).normalized()
    across = (knee - hip) - line * (knee - hip).dot(line)
    hips = arm.pose.bones["Root_M"]
    ahead = hips.matrix.to_3x3() @ arm.data.bones["Root_M"].matrix_local.to_3x3().inverted() @ Vector((0, 0, 1))
    if toes is not None and toes_weight > 0.0:
        wt = 0.7 * max(0.0, min(1.0, float(toes_weight)))
        ahead = ahead.normalized() * (1.0 - wt) + toes.normalized() * wt
    ahead = (ahead - line * ahead.dot(line)).normalized()
    clear = pose * max(0.0, min(1.0, across.dot(ahead) * metres / 0.05))
    way = ((across.normalized() * clear + ahead * (1.0 - clear)) if across.length > 1e-6 else ahead).normalized()
    if memo is not None:
        # Cap knee-plane swing per frame (12 degrees with anatomy, 45 without) so a leg crossing
        # vertical mid-step cannot snap sideways in one frame.
        before = memo.get("way")
        lim = math.radians(12.0 if ANAT["on"] else 45.0)
        if before is not None and way.dot(before) < math.cos(lim):
            axis = before.cross(way)
            axis = axis.normalized() if axis.length > 1e-6 else line
            way = Quaternion(axis, lim) @ before
        memo["way"] = way.copy()
    return hip + line * (knee - hip).dot(line) + way * 0.3 / metres


def toes_lead(arm, side, ankle, up):
    """The way a foot placed at <ankle> (armature space) points, flat across the ground, and how
    far its knee hinges over that way rather than over her hips' facing (knee_aim's <toes> and
    <toes_weight>): not at all for a foot tilted steeply, whose flat way is short, or pointing well
    off her hips' facing, faded in between rather than cut off in one frame. The way is None where
    the weight is nil."""
    rest_b = arm.data.bones
    toes_way = ankle.to_3x3() @ (rest_b[f"Ankle_{side}"].matrix_local.to_3x3().inverted()
                                 @ (rest_b[f"Toes_{side}"].head_local - rest_b[f"Ankle_{side}"].head_local))
    toes_way = toes_way.normalized()
    flat_way = toes_way - up * toes_way.dot(up)
    hips_way = facing_of(arm, up)
    w_len = max(0.0, min(1.0, (flat_way.length - 0.45) / 0.30))
    w_dir = max(0.0, min(1.0, (flat_way.normalized().dot(hips_way) + 0.2) / 0.4)) if flat_way.length > 1e-4 else 0.0
    weight = w_len * w_dir
    return (flat_way if weight > 1e-4 else None), weight


def is_arm_bone(name):
    """A bone of an arm or hand, from the scapula out."""
    return name.endswith(("_L", "_R")) and name.startswith(("Scapula", "Shoulder", "Elbow", "Wrist", "Thumb", "Index", "Middle", "Ring", "Pinky"))


def facing_of(arm, up):
    """The way her hips face (the rig faces +Z at rest), flat across the ground, armature space."""
    hips = arm.pose.bones["Root_M"]
    ahead = hips.matrix.to_3x3() @ arm.data.bones["Root_M"].matrix_local.to_3x3().inverted() @ Vector((0, 0, 1))
    return (ahead - up * ahead.dot(up)).normalized()


def wrap_hand(arm, side, at, axis, radius, pole=None, memo=None):
    """Where a wrist goes, and how it turns (armature space), for a hand closed round a rod at
    <at> running along <axis>: the knuckles go on in the line of the forearm, squared to the rod,
    the palm faces across it to whichever side turns the wrist least, and the rod lies in the
    hollow of the palm. Solved twice, since the forearm's line follows the wrist. With no <pole>
    the elbow goes down and out from her side (elbow_out). <memo>
    (a dict kept from frame to frame) holds the palm's side, which is chosen once and then kept
    nearest the frame before: chosen afresh it flips where the two sides are near even. Returns
    the wrist's placement and the pole used."""
    wrist = arm.pose.bones[f"Wrist_{side}"]
    rest = arm.data.bones
    half = 0.5 * (rest[f"MiddleFinger1_{side}"].head_local - rest[f"Wrist_{side}"].head_local).length
    palm_rest = rest[f"Wrist_{side}"].matrix_local.to_3x3().inverted() @ rest_palm(arm, side)
    # Every bone the trial reach may turn (an anatomical reach turns the shoulder blade and the
    # twist bones too), so the arm is left exactly as it was.
    chain = [arm.pose.bones[f"{n}_{side}"] for n in ("Scapula", "Shoulder", "ShoulderPart1", "Elbow", "ElbowPart1", "Wrist")
             if f"{n}_{side}" in arm.pose.bones]
    saved = [pb.matrix_basis.copy() for pb in chain]
    goal = wrist.matrix.copy()
    if pole is None:
        pole = elbow_out(arm, side)
    for _ in range(2):
        fore = wrist.head - arm.pose.bones[f"Elbow_{side}"].head
        knuckles = fore - axis * fore.dot(axis)
        if knuckles.length < 1e-6:
            knuckles = axis.orthogonal()
        knuckles.normalize()
        palm = axis.cross(knuckles).normalized()
        before = memo.get("palm") if memo is not None else None
        if (before if before is not None else wrist.matrix.to_3x3() @ palm_rest).dot(palm) < 0:
            palm = -palm
        if memo is not None:
            memo["next"] = palm.copy()
        place = at - palm * (radius + 0.02) - knuckles * half
        goal = Matrix.LocRotScale(place, hand_turn(arm, side, knuckles, palm=palm), wrist.matrix.to_scale())
        reach(arm, side, place, pole=pole)
        bpy.context.view_layer.update()
    # Leave the arm as it was: the caller bends it to the goal at its own weight.
    for pb, m in zip(chain, saved):
        pb.matrix_basis = m
    bpy.context.view_layer.update()
    if memo is not None:
        memo["palm"] = memo.pop("next")
    return goal, pole


def grip_point(obj, bone, share):
    """A point on a prop's part, in its bone's own frame: <share> of the way from the bone's head
    to the part's farthest vertex at rest (a bipod leg's hinge to its foot)."""
    data = obj.data.bones[bone]
    head = data.head_local
    far = head
    for mesh in (o for o in obj.children_recursive if o.type == "MESH"):
        group = mesh.vertex_groups.get(bone)
        if group is None:
            continue
        rel = obj.matrix_world.inverted() @ mesh.matrix_world
        for v in mesh.data.vertices:
            if v.groups and max(v.groups, key=lambda g: g.weight).group == group.index:
                p = rel @ v.co
                if (p - head).length > (far - head).length:
                    far = p
    return data.matrix_local.inverted() @ head.lerp(far, share)


def prop_placement(ref, frame):
    """Where a reference prop's mesh sits at <frame> of its own take: the placement of its
    "Prop" bone (which the GFL2 prop takes move, and the mesh follows) undone from rest. A team
    prop at rest placed there shows the mesh where the scene had it. A Doll weapon's rig has no
    "Prop" bone: its takes move "Weapon" under a root that stays still (Porcelain's rifle)."""
    scene.frame_set(int(frame))
    moving = ref.data.bones.get("Prop") or ref.data.bones.get("Weapon") or ref.data.bones[0]
    return ref.matrix_world @ ref.pose.bones[moving.name].matrix @ moving.matrix_local.inverted()


def read_tracks():
    """Read every reference placement the states ask for, then drop the reference objects."""
    for state in spec["states"]:
        for pname, how in state["props"].items():
            if not isinstance(how, dict):
                continue
            if "grips_ref" in how:
                g = how["grips_ref"]
                if g["prop_ref"].startswith("idle:"):
                    pobj, carm = props[g["prop_ref"][5:]], members[g["carrier_ref"][5:]]
                    assign(reset(carm), action_for(carm, spec["formation_clip"][carm.name]))
                    pad = reset(pobj)
                    pobj.matrix_parent_inverse, pobj.matrix_basis = (x.copy() for x in prop_base[pobj.name])
                    assign(pad, action_for(pobj, spec["prop_idle"][pobj.name]))
                    placed = prop_placement(pobj, g["frame"])
                    for side in ("L", "R"):
                        key = ("grip", g["prop_ref"], g["carrier_ref"], side, g["frame"])
                        if key not in tracks:
                            wrist = no_scale(carm.matrix_world @ carm.pose.bones[f"Wrist_{side}"].matrix)
                            tracks[key] = no_scale(placed).inverted() @ wrist
                            elbow = carm.matrix_world @ carm.pose.bones[f"Elbow_{side}"].head
                            tracks[("grip_elbow",) + key[1:]] = no_scale(placed).inverted() @ elbow
                    reset(carm)
                    reset(pobj)
                else:
                    ref, carrier = extras[g["prop_ref"]], extras[g["carrier_ref"]]
                    for side in ("L", "R"):
                        key = ("grip", g["prop_ref"], g["carrier_ref"], side, g["frame"])
                        if key not in tracks:
                            placed = prop_placement(ref, g["frame"])
                            wrist = no_scale(carrier.matrix_world @ carrier.pose.bones[f"Wrist_{side}"].matrix)
                            tracks[key] = no_scale(placed).inverted() @ wrist
                            elbow = carrier.matrix_world @ carrier.pose.bones[f"Elbow_{side}"].head
                            tracks[("grip_elbow",) + key[1:]] = no_scale(placed).inverted() @ elbow
            if "match" in how:
                m = how["match"]
                key = ("match", m["prop_ref"], m["carrier_ref"], how.get("bone", "Wrist_R"), m["frame"])
                if key not in tracks and m["prop_ref"].startswith("idle:"):
                    # Held as the team's own idle holds it ("idle:<prop>" in "idle:<member>"'s
                    # hand): both play their native idle and the relation is read at <frame>.
                    pobj, carm = props[m["prop_ref"][5:]], members[m["carrier_ref"][5:]]
                    assign(reset(carm), action_for(carm, spec["formation_clip"][carm.name]))
                    pad = reset(pobj)
                    pobj.matrix_parent_inverse, pobj.matrix_basis = (x.copy() for x in prop_base[pobj.name])
                    assign(pad, action_for(pobj, spec["prop_idle"][pobj.name]))
                    placed = prop_placement(pobj, m["frame"])
                    wrist = no_scale(carm.matrix_world @ carm.pose.bones[key[3]].matrix)
                    tracks[key] = wrist.inverted() @ placed
                    reset(carm)
                    reset(pobj)
                if key not in tracks:
                    ref, carrier = extras[m["prop_ref"]], extras[m["carrier_ref"]]
                    placed = prop_placement(ref, m["frame"])
                    wrist = no_scale(carrier.matrix_world @ carrier.pose.bones[key[3]].matrix)
                    tracks[key] = wrist.inverted() @ placed
            elif "follow" in how:
                key = ("follow", how["prop_ref"], tuple(how["range"]))
                if key not in tracks:
                    first, last = how["range"]
                    tracks[key] = [prop_placement(extras[how["prop_ref"]], f) for f in range(int(first), int(last) + 1)]
                if how.get("bones"):
                    # The named bones' own poses through the same frames, as bases.
                    ref = extras[how["prop_ref"]]
                    own = []
                    for f in range(int(how["range"][0]), int(how["range"][1]) + 1):
                        scene.frame_set(f)
                        own.append({b: ref.pose.bones[b].matrix_basis.copy() for b in how["bones"]})
                    tracks[("follow_bones", how["prop_ref"], tuple(how["range"]))] = own
            held_as = [(x["as"]["bone"], {"carrier": x["as"]["holder"], "bone": x["as"].get("wrist", "Wrist_R"),
                                          "frame": x["as"].get("frame", 1)})
                       for x in how.get("bone_sling", {}).values() if "as" in x]
            for bname, m in list(how.get("bone_match", {}).items()) + held_as:
                # A single bone of a prop held by a crew member as the team's idle has it: both
                # play their native idle and the bone's placement is read off her bone at <frame>.
                pobj = props[pname]
                key = ("bone_match", pobj.name, bname, m["carrier"], m["bone"], m["frame"])
                if key not in tracks:
                    carm = members[m["carrier"]]
                    assign(reset(carm), action_for(carm, spec["formation_clip"][carm.name]))
                    pad = reset(pobj)
                    pobj.matrix_parent_inverse, pobj.matrix_basis = (x.copy() for x in prop_base[pobj.name])
                    assign(pad, action_for(pobj, spec["prop_idle"][pobj.name]))
                    scene.frame_set(int(m["frame"]))
                    held = no_scale(pobj.matrix_world @ pobj.pose.bones[bname].matrix)
                    wrist = no_scale(carm.matrix_world @ carm.pose.bones[m["bone"]].matrix)
                    tracks[key] = wrist.inverted() @ held
                    reset(carm)
                    reset(pobj)
        if "anchor" in state:
            # The placement that takes the anchor prop from where the reference scene has it to
            # where the team's own idle has it at its first frame.
            a = state["anchor"]
            key = ("anchor", a["prop"], a["ref"], a.get("frame", 1))
            if key not in tracks:
                pobj = props[a["prop"]]
                pad = reset(pobj)
                pobj.matrix_parent_inverse, pobj.matrix_basis = (x.copy() for x in prop_base[pobj.name])
                assign(pad, action_for(pobj, spec["prop_idle"][pobj.name]))
                home = no_scale(prop_placement(pobj, 1))
                there = no_scale(prop_placement(extras[a["ref"]], a.get("frame", 1)))
                tracks[key] = home @ there.inverted()
                reset(pobj)
                print(f"anchor {a['prop']}: turned {math.degrees(tracks[key].to_euler().z):.1f} deg, moved {tuple(round(v, 3) for v in tracks[key].translation)}")
    for o in extra_objects:
        if o.name in bpy.data.objects:
            bpy.data.objects.remove(o)
    print(f"read {len(tracks)} reference track(s)")


read_tracks()


def read_closed_hands():
    """Every grip's closed hand ("close"), read off its clip before any state is built, since
    reading a pose takes the carrier's take away."""
    closed = {}
    for state in spec["states"]:
        for how in state["props"].values():
            if not isinstance(how, dict):
                continue
            holds = [(how.get("carrier"), how.get("grips", {}))]
            if isinstance(how.get("grips_ref"), dict) and how["grips_ref"].get("close"):
                holds.append((how.get("carrier"), {"_": how["grips_ref"]}))
            holds += [(s.get("carrier"), s.get("grips", {})) for s in how.get("bone_sling", {}).values()]
            for carrier, grips in holds:
                for g in grips.values():
                    c = g.get("close") if isinstance(g, dict) else None
                    if not c:
                        continue
                    key = (carrier, c["clip"], c.get("of", carrier), c.get("frame", 1))
                    if key not in closed:
                        arm = members[carrier]
                        basis = pose_at(arm, action_for(members[key[2]], c["clip"]), key[3])
                        closed[key] = {n: Matrix.LocRotScale(*b) for n, b in basis.items()}
                        reset(arm)
    return closed


for _name in spec.get("prop_idle_unscaled", []):
    for fc in fcurves(action_for(props[_name], spec["prop_idle"][_name])):
        if fc.data_path.startswith("pose.bones[") and fc.data_path.endswith(".scale"):
            for kp in fc.keyframe_points:
                kp.co.y = kp.handle_left.y = kp.handle_right.y = 1.0
            fc.update()

closed_hands = read_closed_hands()

for mname, arm in members.items():
    places[mname] = formation(arm)
    print(f"formation {mname}: root at {tuple(round(v, 3) for v in places[mname][0])} turned {tuple(round(v, 3) for v in places[mname][1])}")


def colour_maps():
    """Wire each material's colour map from the exported textures, by the material's name
    (member, part), the way the Unity bake maps them."""
    files = {}
    for d in spec.get("texture_dirs", []):
        for f in os.listdir(d):
            if f.lower().endswith(".png"):
                files.setdefault(f[:-4].lower(), os.path.join(d, f))
    parts = (("eyelash", "face_d"), ("eye", "eye_d"), ("face", "face_d"), ("fringe", "hair_d"),
             ("hair", "hair_d"), ("helmet", "helmet_d"), ("upper", "upper_d"), ("lower", "lower_d"))
    for mat in bpy.data.materials:
        base = re.sub(r"\.\d+$", "", mat.name).lower()
        if spec.get("visor_alpha") and "helmet_ubertrans" in base and mat.node_tree:
            bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
            if bsdf is not None:
                for n in [nd for nd in mat.node_tree.nodes if nd.type in ("TEX_IMAGE", "NORMAL_MAP")]:
                    mat.node_tree.nodes.remove(n)
                bsdf.inputs["Base Color"].default_value = (0.55, 0.68, 0.82, 1.0)
                bsdf.inputs["Roughness"].default_value = 0.12
                bsdf.inputs["Alpha"].default_value = 0.25
                mat.diffuse_color = (0.55, 0.68, 0.82, 0.25)
                if hasattr(mat, "surface_render_method"):
                    mat.surface_render_method = "BLENDED"
                if hasattr(mat, "show_transparent_back"):
                    mat.show_transparent_back = False
                continue
        m = re.match(r"(c_.+?_slg)_(.+)$", base)
        path = None
        if m:
            path = next((files.get(f"{m.group(1)}_{tex}") for key, tex in parts if m.group(2).startswith(key)), None)
        elif base.startswith(tuple(spec.get("prop_materials", []))):
            stem = base.replace("_uber", "")
            path = files.get(f"{stem}_d") or next((p for k, p in files.items() if k.startswith(stem.split("_lod")[0]) and k.endswith("_d")), None)
        if not path or not mat.node_tree:
            continue
        bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf is None:
            continue
        tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(path, check_existing=True)
        mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
        # Solid shading coloured by texture shows the material's active image node.
        mat.node_tree.nodes.active = tex
        if "eyenewadd" in base or "eyenewmul" in base:
            bsdf.inputs["Alpha"].default_value = 0.0


def write_review(path):
    """One .blend with every state back to back on the timeline, each marked by name: the crew
    and props play each state's baked action in turn, ready to watch with Space."""
    objs = {o.name: o for o in list(members.values()) + list(props.values()) + [motion]}
    for o in objs.values():
        reset(o)
    scene.timeline_markers.clear()
    start = 1
    for name, length, keep in review:
        scene.timeline_markers.new(name, frame=start)
        for oname, act in keep.items():
            if act is None:
                continue
            ad = objs[oname].animation_data_create()
            track = ad.nla_tracks[0] if ad.nla_tracks else ad.nla_tracks.new()
            strip = track.strips.new(f"{name}", start, act)
            # A first-frame pose is one key, held until the next state's strip.
            strip.extrapolation = "HOLD_FORWARD" if first_only else "NOTHING"
        start += 10 if first_only else length
    scene.frame_start, scene.frame_end = 1, start - 1
    cam = bpy.data.objects.get("preview_cam")
    if cam:
        bpy.data.objects.remove(cam)
    colour_maps()
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                space = area.spaces[0]
                # Material preview is not offered in a background session, so the file opens
                # in solid shading coloured by each material's texture.
                space.shading.type = "SOLID"
                space.shading.color_type = "TEXTURE"
                space.region_3d.view_location = Vector((0, 0, 0.8))
                space.region_3d.view_distance = 5.0
                space.region_3d.view_perspective = "PERSP"
    scene.frame_set(1)
    bpy.ops.wm.save_as_mainfile(filepath=path)
    print(f"review {path}: {len(review)} states, {start - 1} frames, markers at {[m.frame for m in scene.timeline_markers]}")


only = set(_args[2:])
# A transition reads the states it joins and the states its key poses come from, so naming one
# builds them too.
for state in spec["states"]:
    if "between" in state and state["name"] in only:
        only.update(state["between"])
        for part in state.get("crew", {}).values():
            only.update(k["pose"][0] for k in part.get("keys", []) if isinstance(k.get("pose"), list))
for state in spec["states"]:
    if first_only and "between" in state:
        continue
    if not only or state["name"] in only:
        (build_transition if "between" in state else build)(state)
if spec.get("review"):
    write_review(spec["review"].replace(".blend", "_first.blend") if first_only else spec["review"])
