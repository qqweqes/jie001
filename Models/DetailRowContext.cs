namespace CadPlugins.Models
{
    /// <summary>明细表行上下文：主行或电机附带行绑定同一设备块与电机序号。</summary>
    public sealed class DetailRowContext
    {
        public EquipmentModel Equipment { get; set; }

        /// <summary>0=主行（第 1 台电机）；1 起为附带行。</summary>
        public int MotorIndex { get; set; }

        public bool IsMotorSubRow => MotorIndex > 0;

        public static DetailRowContext Main(EquipmentModel equipment) =>
            new DetailRowContext { Equipment = equipment, MotorIndex = 0 };

        public static DetailRowContext MotorSub(EquipmentModel equipment, int motorIndex) =>
            new DetailRowContext { Equipment = equipment, MotorIndex = motorIndex };

        public static DetailRowContext FromTag(object tag)
        {
            if (tag is DetailRowContext ctx) return ctx;
            if (tag is EquipmentModel eq) return Main(eq);
            return null;
        }

        public static EquipmentModel GetEquipment(object tag)
        {
            var ctx = FromTag(tag);
            return ctx?.Equipment ?? (tag as EquipmentModel);
        }
    }
}
