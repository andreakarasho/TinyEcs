using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>An event of the walk: a foot stands. For the observers of <see cref="On{TEvent}"/>.</summary>
struct Footstep
{
	public bool IsLeft;
}

/// <summary>Resource: a figure of 24 joints that is made in code, 1.8 metres high, with one mesh that they bend, a face that blinks and smiles, and three clips. It looks along Z.</summary>
sealed class Character
{
	// Of the left side, where X is above 0. The right side has the same from Shoulder on, Side later.
	private const int Hips = 0, Belly = 1, Chest = 2, Neck = 3, Head = 4, Hair = 5, Shoulder = 6, Arm = 7, Forearm = 8, Hand = 9, Fingers = 10, Thigh = 11, Shin = 12, Foot = 13, Toes = 14, Side = 9;

	/// <summary>A round of the walk, two steps, in seconds.</summary>
	public const float WalkSeconds = 1;
	/// <summary>How long it takes to wave once.</summary>
	public const float WaveSeconds = 0.8f;
	// The part of the round in which a foot is on the floor, and how far the body goes in it.
	private const float Stance = 0.6f, Stride = 0.6f;

	/// <summary>Metres per second at which the feet of the walk do not slide.</summary>
	public const float Speed = Stride / (Stance * WalkSeconds);

	/// <summary>As many as a face has that follows that of an actor.</summary>
	public const int ManyExpressions = 52;
	/// <summary>The numbers of the morph targets. Those above only move the mouth a little, each another way.</summary>
	public const int Blink = 0, Smile = 1;
	private static readonly AnimationTargetId s_face = AnimationTargetId.FromNames("Face");

	// Where they are at rest. None is turned then.
	private static readonly (string Name, int Parent, Vector3 At)[] s_joints = Joints();

	/// <summary>Of the graph. <see cref="WaveArm"/> moves the right arm alone, and <see cref="Breathe"/> is added to what the others do.</summary>
	public readonly AnimationNodeIndex Walk, Wave, WaveArm, Breathe;
	private readonly Handle<AnimationGraph> _graph;
	private readonly Handle<Mesh> _mesh;
	private readonly Handle<StandardMaterial> _material;
	private readonly int _expressions;
	private readonly Matrix4x4[] _inverseBindposes = [.. s_joints.Select(joint => Matrix4x4.CreateTranslation(-joint.At))];
	private readonly AnimationTargetId[] _targets = [.. s_joints.Select((_, i) => AnimationTargetId.FromNames(PathOf(i)))];

	/// <param name="walksOnly">Whether its graph has nothing but the walk, without a <see cref="Footstep"/>.</param>
	/// <param name="expressions">How many morph targets its mesh has: 0, for a figure without a mouth, or 2 at least.</param>
	public Character(Assets<Mesh> meshes, Assets<StandardMaterial> materials, Assets<AnimationClip> clips, Assets<AnimationGraph> graphs, bool walksOnly = false, int expressions = 2)
	{
		_expressions = expressions;
		_mesh = meshes.Add(Body(expressions));
		_material = materials.Add(new() { PerceptualRoughness = 0.8f });
		var walk = ClipOf(WalkSeconds, WalkAt);
		// With 0 too: what only one clip moves it moves whole, so without this curve a smile would not fade.
		if (expressions > 0)
			walk.AddCurve(s_face, expressions == ManyExpressions ? Speaks() : AnimationCurve.Weights([0], new float[expressions], expressions));
		if (walksOnly)
		{
			_graph = graphs.Add(AnimationGraph.FromClip(clips.Add(walk), out Walk));
			return;
		}
		walk.AddEvent(0.1f * WalkSeconds, new Footstep { IsLeft = true });
		walk.AddEvent(0.6f * WalkSeconds, new Footstep());
		var waves = ClipOf(WaveSeconds, WaveAt);
		if (expressions > 0)
			waves.AddCurve(s_face, AnimationCurve.Weights([0], [.. Enumerable.Range(0, expressions).Select(i => i == Smile ? 1f : 0)], expressions));
		var wave = clips.Add(waves);

		var graph = new AnimationGraph();
		var body = graph.AddAdditiveBlend(1, graph.Root);
		var moves = graph.AddBlend(1, body); // what is added to
		(Walk, Wave, WaveArm) = (graph.AddClip(clips.Add(walk), 1, moves), graph.AddClip(wave, 1, moves), graph.AddClip(wave, 1, moves));
		Breathe = graph.AddClip(clips.Add(ClipOf(4, BreatheAt)), 1, body);
		const int Rest = 0;
		for (var i = 0; i < _targets.Length; i++)
		{
			if (i is < Side + Shoulder or > Side + Fingers)
				graph.AddTargetToMaskGroup(_targets[i], Rest);
		}
		graph.SetMask(WaveArm, Rest);
		_graph = graphs.Add(graph);
	}

	public AnimationTargetId FootOf(bool isLeft) => _targets[isLeft ? Foot : Side + Foot];

	/// <summary>One that stands still, until its root, which this returns, gets an <see cref="AnimationPlayer"/>.</summary>
	public EntityCommands Spawn(Commands commands)
	{
		var root = commands.Spawn().Insert(new Transform()).Insert(Visibility.Inherited).Insert(new AnimationGraphHandle { Graph = _graph });
		var joints = new ulong[s_joints.Length];
		for (var i = 0; i < joints.Length; i++)
		{
			var (_, parent, at) = s_joints[i];
			joints[i] = commands.Spawn()
				.Insert(new Transform { Translation = parent < 0 ? at : at - s_joints[parent].At })
				.Insert(_targets[i])
				.Insert(new AnimatedBy { Player = root.Id }).Id;
			commands.AddChild(parent < 0 ? root.Id : joints[parent], joints[i]);
		}
		var body = commands.Spawn()
			.Insert(new Mesh3d { Mesh = _mesh })
			.Insert(new MeshMaterial3d<StandardMaterial> { Material = _material })
			.Insert(new SkinnedMesh { InverseBindposes = _inverseBindposes, Joints = joints });
		if (_expressions > 0)
		{
			body.Insert(new MorphWeights(new float[_expressions])).Insert(new MeshMorphWeights()) // its own weights
				.Insert(s_face).Insert(new AnimatedBy { Player = root.Id }).Insert(new Blinks());
		}
		root.AddChild(body);
		return root;
	}

	private static (string, int, Vector3)[] Joints()
	{
		(string Name, int Parent, Vector3 At)[] middle =
		[
			("Hips", -1, new(0, 0.95f, 0)), ("Belly", Hips, new(0, 1.08f, 0)), ("Chest", Belly, new(0, 1.25f, 0)),
			("Neck", Chest, new(0, 1.48f, 0)), ("Head", Neck, new(0, 1.58f, 0)), ("Hair", Head, new(0, 1.75f, -0.12f)),
		];
		(string Name, int Parent, Vector3 At)[] side =
		[
			("shoulder", Chest, new(0.08f, 1.42f, 0)), ("arm", Shoulder, new(0.235f, 1.42f, 0)), ("forearm", Arm, new(0.235f, 1.15f, 0)),
			("hand", Forearm, new(0.235f, 0.91f, 0)), ("fingers", Hand, new(0.235f, 0.845f, 0)),
			("thigh", Hips, new(0.085f, 0.92f, 0)), ("shin", Thigh, new(0.085f, 0.5f, 0)), ("foot", Shin, new(0.085f, 0.09f, 0)), ("toes", Foot, new(0.085f, 0.03f, 0.12f)),
		];
		return
		[
			.. middle,
			.. side.Select(joint => ("Left " + joint.Name, joint.Parent, joint.At)),
			.. side.Select(joint => ("Right " + joint.Name, joint.Parent < Shoulder ? joint.Parent : joint.Parent + Side, joint.At * new Vector3(-1, 1, 1))),
		];
	}

	private static string[] PathOf(int joint) => joint < 0 ? [] : [.. PathOf(s_joints[joint].Parent), s_joints[joint].Name];

	/// <param name="seconds">Its length.</param>
	/// <param name="poseAt">Of a time from 0 to 1: how far the hips are from where they rest, and how each joint is turned; the default for one that the clip leaves alone.</param>
	private static AnimationClip ClipOf(float seconds, Func<float, (Vector3 Hips, Quaternion[] Turns)> poseAt)
	{
		const int Keys = 48;
		var times = new float[Keys + 1];
		var poses = new (Vector3 Hips, Quaternion[] Turns)[Keys + 1];
		for (var key = 0; key <= Keys; key++)
			// The last is the first, so that it goes round.
			(times[key], poses[key]) = (seconds * key / Keys, poseAt(key % Keys / (float)Keys));
		var clip = new AnimationClip();
		for (var i = 0; i < s_joints.Length; i++)
		{
			if (poses[0].Turns[i] != default)
				clip.AddCurve(AnimationTargetId.FromNames(PathOf(i)), AnimationCurve.Rotation(times, [.. poses.Select(pose => pose.Turns[i])]));
		}
		if (poses[0].Turns[Hips] != default)
			clip.AddCurve(AnimationTargetId.FromNames(PathOf(Hips)), AnimationCurve.Translation(times, [.. poses.Select(pose => s_joints[Hips].At + pose.Hips)]));
		return clip;
	}

	/// <summary>About five expressions at a time, one after the other, once through all of them.</summary>
	private static AnimationCurve Speaks()
	{
		const int Keys = ManyExpressions;
		return AnimationCurve.Weights([.. Enumerable.Range(0, Keys + 1).Select(key => WalkSeconds * key / Keys)],
			[.. from key in Enumerable.Range(0, Keys + 1) from i in Enumerable.Range(0, ManyExpressions)
				let apart = Math.Abs(key % Keys - i) select MathF.Max(1 - Math.Min(apart, Keys - apart) / 2.5f, 0)], ManyExpressions);
	}

	// About X, above 0: what hangs goes backwards, what stands forwards. About Y: to its left. About Z: the left arm goes up.
	private static Quaternion Turn(float x, float y = 0, float z = 0) => Quaternion.CreateFromYawPitchRoll(y, x, z);

	private static (Vector3, Quaternion[]) WalkAt(float time)
	{
		var turns = new Quaternion[s_joints.Length];
		// The left foot is in front at 0, and the hips are lowest when both are on the floor.
		var (cos, twice) = (MathF.Cos(time * MathF.Tau), MathF.Cos(time * 2 * MathF.Tau));
		var hips = new Vector3(0, -0.035f - 0.015f * twice, 0);
		(turns[Hips], turns[Belly], turns[Chest]) = (Quaternion.Identity, Turn(0.05f, 0.05f * cos), Turn(0, 0.1f * cos));
		(turns[Neck], turns[Head], turns[Hair]) = (Turn(0, -0.07f * cos), Turn(-0.03f, -0.07f * cos), Turn(0.35f + 0.15f * twice, 0, 0.08f * cos));
		foreach (var side in (ReadOnlySpan<int>)[0, Side])
		{
			// The right side does the same half a round later. An arm is behind when the leg of its side is in front.
			var (forward, outwards) = side == 0 ? (cos, 1) : (-cos, -1);
			(turns[side + Shoulder], turns[side + Arm], turns[side + Forearm]) = (Quaternion.Identity, Turn(0.45f * forward, 0, 0.1f * outwards), Turn(-0.4f + 0.25f * forward));
			(turns[side + Hand], turns[side + Fingers]) = (Turn(-0.1f), Turn(-0.4f));
			(turns[side + Thigh], turns[side + Shin], turns[side + Foot], turns[side + Toes]) = LegAt((time + (side == 0 ? 0 : 0.5f)) % 1, s_joints[Thigh].At.Y + hips.Y);
		}
		return (hips, turns);
	}

	/// <summary>How a leg is turned so that its foot is on its way.</summary>
	/// <param name="time">0 when the heel touches the floor in front, up to 1.</param>
	/// <param name="hip">How high the thigh begins.</param>
	private static (Quaternion Thigh, Quaternion Shin, Quaternion Foot, Quaternion Toes) LegAt(float time, float hip)
	{
		const float Upper = 0.42f, Lower = 0.41f, HeelUp = 0.6f, ToesUp = -0.25f;
		static float Smooth(float from, float to, float at) => Math.Clamp((at - from) / (to - from), 0, 1) is var t ? t * t * (3 - 2 * t) : 0;
		// How far the foot is tipped onto its toes, and the way of its ball, on which it stands: with the floor, then through the air.
		var swing = Math.Max((time - Stance) / (1 - Stance), 0);
		var tipped = time < Stance ? ToesUp * (1 - Smooth(0, 0.1f, time)) + HeelUp * Smooth(0.35f, Stance, time) : HeelUp + (ToesUp - HeelUp) * Smooth(0, 0.8f, swing);
		var front = Stride / 2 + 0.12f;
		var ball = new Vector2(time < Stance ? front - Stride * time / Stance : front - Stride + Stride * Smooth(0, 1, swing),
			// On the heel, 0.18 behind it, it is higher.
			0.03f + 0.18f * MathF.Sin(Math.Max(-tipped, 0)) + 0.06f * MathF.Sin(swing * MathF.PI));
		var (sin, cos) = MathF.SinCos(tipped);
		// The ankle is 0.12 behind the ball and 0.06 above it. Its place is as Z and Y, seen from the hip.
		var ankle = ball + new Vector2(0.06f * sin - 0.12f * cos, 0.06f * cos + 0.12f * sin) - new Vector2(0, hip);
		// Two sides and a third that they can reach make a triangle, with the knee in front.
		var reach = MathF.Min(ankle.Length(), Upper + Lower - 0.001f);
		var thigh = MathF.Atan2(-ankle.X, -ankle.Y) - MathF.Acos((Upper * Upper + reach * reach - Lower * Lower) / (2 * Upper * reach));
		var shin = MathF.PI - MathF.Acos((Upper * Upper + Lower * Lower - reach * reach) / (2 * Upper * Lower));
		return (Turn(thigh), Turn(shin), Turn(tipped - thigh - shin), Turn(-Math.Max(tipped, 0) * (1 - swing)));
	}

	private static (Vector3, Quaternion[]) WaveAt(float time)
	{
		var turns = new Quaternion[s_joints.Length];
		Array.Fill(turns, Quaternion.Identity);
		var sin = MathF.Sin(time * MathF.Tau);
		(turns[Chest], turns[Head], turns[Hair]) = (Turn(0, 0, 0.03f), Turn(0, 0, 0.08f + 0.02f * sin), Turn(0.1f, 0, 0.06f * sin));
		(turns[Arm], turns[Forearm]) = (Turn(0, 0, 0.08f), Turn(-0.15f));
		// The right one is up.
		(turns[Side + Shoulder], turns[Side + Arm], turns[Side + Forearm], turns[Side + Hand]) = (Turn(0, 0, -0.25f), Turn(0, 0, -1.85f), Turn(0, 0, -0.75f - 0.35f * sin), Turn(0, 0, -0.25f * sin));
		return (default, turns);
	}

	// It begins without a turn: what is added is the way from there.
	private static (Vector3, Quaternion[]) BreatheAt(float time)
	{
		var turns = new Quaternion[s_joints.Length];
		var breath = (1 - MathF.Cos(time * MathF.Tau)) / 2;
		(turns[Chest], turns[Shoulder], turns[Side + Shoulder]) = (Turn(-0.04f * breath), Turn(0, 0, 0.08f * breath), Turn(0, 0, -0.08f * breath));
		return (default, turns);
	}

	/// <summary>A cut through a part of the body.</summary>
	/// <param name="Middle">Its middle.</param>
	/// <param name="Half">Half its size; along the part it is not asked.</param>
	/// <param name="Joint">What moves it.</param>
	/// <param name="Other">What moves it as much, where two parts meet.</param>
	private readonly record struct Cut(Vector3 Middle, Vector3 Half, int Joint, int? Other = null);

	/// <param name="expressions">As in the constructor.</param>
	private static Mesh Body(int expressions)
	{
		var (skin, shirt, trousers, shoes, hair) = (Color.FromHex(0xE0A884FF), Color.FromHex(0x2F9E8FFF), Color.FromHex(0x34406BFF), Color.FromHex(0x5A3A28FF), Color.FromHex(0x4A2A18FF));
		var dark = Color.FromHex(0x202028FF);
		List<Vector3> positions = [];
		List<Vector4> colors = [], weights = [];
		List<VertexJoints> joints = [];
		List<uint> indices = [];
		HashSet<int> eyes = [];
		const float EyeHeight = 1.695f, MouthHalf = 0.038f;

		Up(trousers, 0, (0.84f, 0.145f, 0.095f, Hips, null), (0.88f, 0.16f, 0.11f, Hips, null), (1.01f, 0.15f, 0.105f, Hips, null));
		Up(shirt, 0, (0.98f, 0.145f, 0.1f, Hips, null), (1.02f, 0.14f, 0.098f, Hips, null), (1.08f, 0.135f, 0.095f, Hips, Belly), (1.14f, 0.14f, 0.095f, Belly, null), (1.19f, 0.15f, 0.1f, Belly, null),
			(1.25f, 0.165f, 0.105f, Belly, Chest), (1.31f, 0.175f, 0.11f, Chest, null), (1.42f, 0.175f, 0.105f, Chest, null), (1.485f, 0.1f, 0.075f, Chest, null));
		Up(skin, 0, (1.46f, 0.05f, 0.05f, Chest, null), (1.52f, 0.048f, 0.048f, Neck, null), (1.6f, 0.048f, 0.048f, Neck, Head));
		Up(skin, 0.01f, (1.56f, 0.07f, 0.08f, Head, null), (1.62f, 0.092f, 0.1f, Head, null), (1.76f, 0.095f, 0.1f, Head, null));
		Up(hair, -0.01f, (1.735f, 0.105f, 0.13f, Head, null), (1.8f, 0.1f, 0.12f, Head, null), (1.83f, 0.07f, 0.08f, Head, null));
		Up(hair, -0.105f, (1.6f, 0.097f, 0.025f, Head, null), (1.75f, 0.102f, 0.03f, Head, null));
		Up(hair, -0.155f, (1.46f, 0.012f, 0.012f, Hair, null), (1.53f, 0.035f, 0.03f, Hair, null), (1.7f, 0.038f, 0.034f, Hair, null), (1.765f, 0.025f, 0.025f, Hair, null));
		Up(skin, 0.12f, (1.645f, 0.014f, 0.022f, Head, null), (1.69f, 0.009f, 0.014f, Head, null)); // the nose
		foreach (var side in (ReadOnlySpan<int>)[0, Side])
		{
			var x = side == 0 ? 1 : -1;
			var eye = positions.Count;
			Box(dark, new(0.04f * x, EyeHeight, 0.108f), new(0.013f, 0.018f, 0.008f), Head);
			eyes.UnionWith(Enumerable.Range(eye, positions.Count - eye));
			Box(shirt, new(0.15f * x, 1.42f, 0), new(0.08f, 0.045f, 0.06f), side + Shoulder);
			Limb(shirt, 0.235f * x, 0, (0.92f, 0.036f, 0.036f, Forearm, null), (1.1f, 0.042f, 0.042f, Forearm, null), (1.15f, 0.045f, 0.045f, Forearm, Arm), (1.2f, 0.047f, 0.047f, Arm, null),
				(1.42f, 0.058f, 0.062f, Arm, null), (1.48f, 0.045f, 0.05f, Arm, null));
			Limb(skin, 0.235f * x, 0, (0.775f, 0.016f, 0.03f, Fingers, null), (0.82f, 0.02f, 0.038f, Fingers, null), (0.845f, 0.022f, 0.04f, Fingers, Hand), (0.87f, 0.022f, 0.04f, Hand, null),
				(0.94f, 0.024f, 0.028f, Hand, null));
			Limb(trousers, 0.085f * x, 0, (0.1f, 0.052f, 0.055f, Shin, null), (0.43f, 0.056f, 0.06f, Shin, null), (0.5f, 0.06f, 0.064f, Shin, Thigh), (0.57f, 0.064f, 0.068f, Thigh, null),
				(0.88f, 0.074f, 0.088f, Thigh, null), (0.95f, 0.064f, 0.07f, Thigh, null));
			Limb(shoes, 0.085f * x, -0.005f, (0.03f, 0.044f, 0.055f, Foot, null), (0.135f, 0.044f, 0.048f, Foot, null));
			// Along Z.
			Part(shoes, Vector3.UnitX, Vector3.UnitY,
				[
					new(new(0.085f * x, 0.035f, -0.065f), new(0.04f, 0.035f, 0), side + Foot), new(new(0.085f * x, 0.04f, 0.07f), new(0.05f, 0.04f, 0), side + Foot),
					new(new(0.085f * x, 0.0325f, 0.12f), new(0.052f, 0.0325f, 0), side + Foot, side + Toes), new(new(0.085f * x, 0.025f, 0.2f), new(0.04f, 0.025f, 0), side + Toes),
				]);

			void Limb(Color color, float at, float z, params ReadOnlySpan<(float Y, float X, float Z, int Joint, int? Other)> cuts)
			{
				var all = new Cut[cuts.Length];
				for (var i = 0; i < all.Length; i++)
					all[i] = new(new(at, cuts[i].Y, z), new(cuts[i].X, 0, cuts[i].Z), side + cuts[i].Joint, side + cuts[i].Other);
				Part(color, Vector3.UnitZ, Vector3.UnitX, all);
			}
		}
		var mouth = positions.Count;
		if (expressions > 0)
		{
			// Along X, thinner to its corners.
			Part(Color.FromHex(0x8E3B3BFF), Vector3.UnitY, Vector3.UnitZ,
				[.. new[] { -1, -0.5f, 0, 0.5f, 1 }.Select(at => new Cut(new(at * MouthHalf, 1.618f, 0.11f), new(0, 0.006f - 0.003f * MathF.Abs(at), 0.006f), Head))]);
		}
		var mesh = new Mesh { Positions = [.. positions], Colors = [.. colors], Joints = [.. joints], JointWeights = [.. weights], Indices = [.. indices] };
		mesh.ComputeNormals();
		if (expressions > 0)
		{
			mesh.MorphTargets = [.. Enumerable.Range(0, expressions).Select(target => new MorphTarget
			{
				Name = target switch { Blink => "blink", Smile => "smile", _ => $"mouth {target}" },
				Positions = [.. mesh.Positions.Select((at, i) => MoveOf(target, at, isEye: eyes.Contains(i), isMouth: i >= mouth))],
			})];
			mesh.ComputeMorphNormals();
		}
		return mesh;

		static Vector3 MoveOf(int target, Vector3 at, bool isEye, bool isMouth) => target switch
		{
			// Flat.
			Blink => isEye ? new(0, (EyeHeight - at.Y) * 0.85f, 0) : default,
			// The corners up and apart, the middle down.
			Smile => isMouth && at.X / MouthHalf is var side ? new(0.006f * side, 0.016f * side * side - 0.005f, 0) : default,
			_ => isMouth ? 0.006f * new Vector3(MathF.Cos(target), MathF.Sin(target), 0) : default,
		};

		void Up(Color color, float z, params ReadOnlySpan<(float Y, float X, float Z, int Joint, int? Other)> cuts)
		{
			var all = new Cut[cuts.Length];
			for (var i = 0; i < all.Length; i++)
				all[i] = new(new(0, cuts[i].Y, z), new(cuts[i].X, 0, cuts[i].Z), cuts[i].Joint, cuts[i].Other);
			Part(color, Vector3.UnitZ, Vector3.UnitX, all);
		}

		void Box(Color color, Vector3 middle, Vector3 half, int joint)
			=> Part(color, Vector3.UnitZ, Vector3.UnitX, [new(middle - half * Vector3.UnitY, half, joint), new(middle + half * Vector3.UnitY, half, joint)]);

		// Four sides through all cuts, and two ends. The cuts go along u x v. A side has corners of its own, so that the edges between them are sharp.
		void Part(Color color, Vector3 u, Vector3 v, ReadOnlySpan<Cut> cuts)
		{
			ReadOnlySpan<Vector3> corners = [-u - v, u - v, u + v, v - u];
			for (var side = 0; side < 4; side++)
			{
				for (var i = 0; i < cuts.Length; i++)
				{
					Add(cuts[i], corners[side]);
					Add(cuts[i], corners[(side + 1) % 4]);
					if (i > 0)
						Quad(4, 3, 1, 2);
				}
			}
			foreach (var corner in corners)
				Add(cuts[^1], corner);
			Quad(4, 3, 2, 1);
			for (var i = 3; i >= 0; i--)
				Add(cuts[0], corners[i]);
			Quad(4, 3, 2, 1);

			void Add(in Cut cut, Vector3 corner)
			{
				positions.Add(cut.Middle + corner * cut.Half);
				colors.Add(color.ToLinear());
				joints.Add(new((ushort)cut.Joint, (ushort)(cut.Other ?? 0), 0, 0));
				weights.Add(cut.Other is null ? new(1, 0, 0, 0) : new(0.5f, 0.5f, 0, 0));
			}

			// Its corners as places from the end.
			void Quad(uint a, uint b, uint c, uint d)
			{
				var end = (uint)positions.Count;
				indices.AddRange([end - a, end - b, end - c, end - a, end - c, end - d]);
			}
		}
	}
}

/// <summary>Component: walks around a place, waves while it does, and stops after each round to wave again.</summary>
struct Walker
{
	public Vector3 Middle;
	/// <summary>How far it went in this round, in radians.</summary>
	public float Turned;
	/// <summary>How long it goes on standing and waving, in seconds.</summary>
	public float Waves;
}

/// <summary>Component: closes the eyes of a <see cref="Character"/> now and then.</summary>
struct Blinks
{
	public const float Seconds = 0.2f;
	/// <summary>Until it blinks, in seconds; below 0 while it does.</summary>
	public float Wait;
	public int Count;

	/// <summary>How far the eyes are closed: they go down in a quarter of the time, stay for a half, and go up.</summary>
	public readonly float Closed => Wait < 0 ? Math.Clamp(2 - 4 * MathF.Abs(-Wait / Seconds - 0.5f), 0, 1) : 0;
}

/// <summary>Component: shrinks until it is gone.</summary>
struct Footprint
{
	/// <summary>In seconds.</summary>
	public float Age;
}

/// <summary>Adds the <see cref="Character"/>, and one that is a <see cref="Walker"/>.</summary>
sealed class CharacterPlugin : IPlugin
{
	private const float Radius = 1.1f, PrintSeconds = 4;
	private static readonly TimeSpan s_fade = TimeSpan.FromSeconds(0.3);

	public void Build(App app)
	{
		app.AddResource(new Character(app.GetResource<Assets<Mesh>>(), app.GetResource<Assets<StandardMaterial>>(), app.GetResource<Assets<AnimationClip>>(), app.GetResource<Assets<AnimationGraph>>()));
		app.AddSystem((Commands commands, Res<Character> figure) =>
		{
			AnimationPlayer player = new();
			AnimationTransitions transitions = new();
			transitions.Play(ref player, figure.Value.Walk, TimeSpan.Zero).Repeat();
			player.Play(figure.Value.Breathe).Repeat();
			figure.Value.Spawn(commands).Insert(player).Insert(transitions).Insert(new Walker { Middle = new(2.7f, 0, 2.7f) });
		}).InStage(Stage.Startup).Build();

		app.AddSystem((Query<Data<Transform, Walker, AnimationPlayer, AnimationTransitions>> walkers, Res<Character> figure, Res<Time> time) =>
		{
			foreach (var (transform, walker, player, transitions) in walkers)
			{
				// As fast as its feet go, also while it fades.
				var step = Character.Speed * (player.Ref.Animation(figure.Value.Walk)?.Weight ?? 0) * time.Value.Frame / Radius;
				var (from, to) = (walker.Ref.Turned / MathF.Tau, (walker.Ref.Turned + step) / MathF.Tau);
				// Without the rounds that are over: a sum that only grows becomes too coarse for a step.
				walker.Ref.Turned = MathF.Max(walker.Ref.Turned + step - MathF.Floor(to) * MathF.Tau, 0);
				if (MathF.Floor(to) > MathF.Floor(from))
				{
					walker.Ref.Waves = 3;
					transitions.Ref.Play(ref player.Ref, figure.Value.Wave, s_fade).Repeat();
				}
				else if (walker.Ref.Waves > 0 && (walker.Ref.Waves -= time.Value.Frame) <= 0)
					transitions.Ref.Play(ref player.Ref, figure.Value.Walk, s_fade).Repeat();

				// After a quarter of the round, for so long that it is done before it stops.
				if (MathF.Floor(to - 0.25f) > MathF.Floor(from - 0.25f))
					player.Ref.Start(figure.Value.WaveArm).SetRepeat(RepeatAnimation.Count(4)).SetWeight(0);
				if (player.Ref.Animation(figure.Value.WaveArm) is { } arm)
				{
					// Half a wave to take the arm over from the walk, three, and half a wave to give it back.
					var waved = arm.Completions + arm.SeekTime / Character.WaveSeconds;
					var share = Math.Clamp(MathF.Min(waved, 4 - waved) * 2, 0, 0.99f);
					// The walk has a weight of 1.
					arm.SetWeight(share / (1 - share));
					if (arm.IsFinished)
						player.Ref.Stop(figure.Value.WaveArm);
				}

				var (sin, cos) = MathF.SinCos(walker.Ref.Turned);
				transform.Ref.Translation = walker.Ref.Middle + new Vector3(-cos, 0, sin) * Radius;
				transform.Ref.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, walker.Ref.Turned);
			}
		}).InStage(Stage.Update).Build();

		// After the walk, which writes 0 in each frame, and before the box around the face is computed.
		app.AddSystem((Query<Data<MorphWeights, Blinks>> faces, Res<Time> time) =>
		{
			foreach (var (weights, blinks) in faces)
			{
				ref var blink = ref blinks.Ref;
				if ((blink.Wait -= time.Value.Frame) <= -Blinks.Seconds)
					// After 1.5 to 4.5 seconds, at no rhythm that one notices, but the same in each run.
					blink.Wait = 1.5f + 3 * (++blink.Count * 0.618f % 1);
				weights.Ref[Character.Blink] = blink.Closed;
			}
		}).InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Before(VisibilitySystems.CalculateBounds).Build();

		// As large as a sole.
		var print = app.GetResource<Assets<Mesh>>().Add(Mesh.Plane3d(0.1f, 0.265f));
		var dark = app.GetResource<Assets<StandardMaterial>>().Add(new() { BaseColor = Color.FromHex(0x20262CFF), PerceptualRoughness = 1 });
		app.AddObserver<On<Footstep>, Commands, Res<Character>, Query<View<AnimatedBy, AnimationTargetId, GlobalTransform>>>((step, commands, figure, joints) =>
		{
			foreach (var (by, id, place) in joints)
			{
				if (by.Ref.Player != step.EntityId || id.Ref != figure.Value.FootOf(step.Event.IsLeft))
					continue;
				// The sole reaches farther to the front of the ankle than behind it.
				var middle = Vector3.Transform(new(0, 0, 0.0675f), place.Ref.Value);
				var ahead = Vector3.TransformNormal(Vector3.UnitZ, place.Ref.Value);
				commands.Spawn()
					.Insert(new Footprint())
					.Insert(Pickable.Ignore)
					.Insert(new Mesh3d { Mesh = print })
					.Insert(new MeshMaterial3d<StandardMaterial> { Material = dark })
					.Insert(new NotShadowCaster())
					.Insert(new Transform { Translation = middle with { Y = 0.003f }, Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(ahead.X, ahead.Z)) });
			}
		});
		app.AddSystem((Commands commands, Query<Data<Transform, Footprint>> prints, Res<Time> time) =>
		{
			foreach (var (entity, transform, footprint) in prints)
			{
				footprint.Ref.Age += time.Value.Frame;
				transform.Ref.Scale = new(MathF.Max(1 - footprint.Ref.Age / PrintSeconds, 0));
				if (footprint.Ref.Age >= PrintSeconds)
					commands.Entity(entity.Ref).Despawn();
			}
		}).InStage(Stage.Update).Build();
	}
}
