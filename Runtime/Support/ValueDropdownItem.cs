namespace PD.QuetzInspector
{
    public struct ValueDropdownItem<T> : IValueDropdownItem
    {
        public string Text;
        public T Value;

        public ValueDropdownItem(string text, T value)
        {
            Text = text;
            Value = value;
        }

        public override string ToString()
        {
            if (Text != null)
            {
                return Text;
            }

            return Value == null ? string.Empty : Value.ToString();
        }

        string IValueDropdownItem.GetText()
        {
            return Text;
        }

        object IValueDropdownItem.GetValue()
        {
            return Value;
        }
    }
}