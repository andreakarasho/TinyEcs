namespace TinyEcs.Bevy.Render;

/// <summary>What a <see cref="PassEncoder"/> and a <see cref="ComputeEncoder"/> have in common.</summary>
public abstract class FrameEncoder
{
	private RenderDevice? _device;
	private string _label = "";
	private bool _isOpen, _isReported;

	private protected FrameEncoder() { }

	/// <summary>Whether the pass is open and nothing was wrong in it.</summary>
	private protected bool Records { get; private set; }

	/// <summary>Whether its device can draw indirectly.</summary>
	private protected bool DrawsIndirectly => _device is { DrawsIndirectly: true };

	/// <summary>Sets a bind group.</summary>
	/// <param name="index">Its <c>@group</c>.</param>
	/// <param name="group">The bind group.</param>
	/// <param name="offset">Where its buffer with <see cref="BindingLayout.HasOffset"/> begins, in bytes, a multiple of 256: given when its layout has such a buffer, and null when it has none.</param>
	public void SetBindGroup(int index, BindGroupId group, uint? offset = null)
	{
		if (Records && group.IsNotNull)
			RecordBindGroup(index, group, offset);
		else
			Refuse("it was given a bind group that is none");
	}

	/// <summary>Ends the pass. Whoever began it does.</summary>
	public void End()
	{
		if (_isOpen)
			Close();
		else
			Refuse("");
	}

	/// <summary>Does what <see cref="SetBindGroup"/> says. The pass is open and the group never none.</summary>
	protected abstract void RecordBindGroup(int index, BindGroupId group, uint? offset);

	/// <summary>Ends the pass: once for each that began, also when something was wrong in it or the frame is dropped.</summary>
	protected abstract void RecordEnd();

	internal void Open(RenderDevice device, string label)
	{
		(_device, _label) = (device, label);
		(Records, _isOpen, _isReported) = (true, true, false);
	}

	internal void Close()
	{
		Records = _isOpen = false;
		RecordEnd();
		_device!.Closed(this);
	}

	/// <summary>Reports the first mistake of the pass, and records nothing more in it.</summary>
	internal void Refuse(string mistake)
	{
		if (_isReported || _device is null)
			return;
		_isReported = true;
		Records = false;
		_device.AddMistake(_label, _isOpen ? mistake : "it was used after it ended");
	}
}
