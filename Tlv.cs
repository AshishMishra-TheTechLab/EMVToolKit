using System.Text;


namespace TLV_Parser
{
	public class Tlv
	{
		public string Tag { get; set; }
		public int Length { get; set; }
		public string Value { get; set; }
		public List<Tlv> Children { get; set; } = new List<Tlv>();

		public override string ToString()
		{
			if (Children.Count == 0)
				return $"Tag: {Tag}, Length: {Length}, Value: {Value}";
			else
			{
				var sb = new StringBuilder();
				sb.AppendLine($"Tag: {Tag}, Length: {Length}, Value: [");
				foreach (var child in Children)
					sb.AppendLine("  " + child.ToString());
				sb.AppendLine("]");
				return sb.ToString();
			}
		}
	}


}
