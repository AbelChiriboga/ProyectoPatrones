from odoo import api, fields, models
from odoo.exceptions import AccessError, UserError

APPROVER_GROUPS = ('point_of_sale.group_pos_manager', 'base.group_system')


class PosSaleBlock(models.Model):
    """Venta del POS externo bloqueada por RN-09 ("Regla cumplida").

    La API .NET (usuario técnico pos_integration) crea el registro en estado "blocked" y no puede aprobarlo.
    Un administrador del Punto de Venta lo desbloquea ("approved"); la API registra entonces la misma
    operación y la marca como "used".
    """

    _name = 'pos.sale.block'
    _description = 'Venta POS bloqueada por regla de negocio'
    _order = 'create_date desc, id desc'
    _rec_name = 'operation_id'

    operation_id = fields.Char('Operación', required=True, readonly=True, index=True, copy=False)
    cashier = fields.Char('Cajero', readonly=True)
    units = fields.Integer('Productos en detalle', readonly=True)
    amount_total = fields.Float('Total', digits=(16, 2), readonly=True)
    currency = fields.Char('Moneda', readonly=True)
    rule_name = fields.Char('Regla', readonly=True)
    line_ids = fields.One2many('pos.sale.block.line', 'block_id', string='Productos', readonly=True)
    state = fields.Selection(
        [('blocked', 'Bloqueada'), ('approved', 'Desbloqueada'), ('used', 'Usada')],
        string='Estado', required=True, default='blocked', readonly=True, index=True, copy=False)
    approved_by = fields.Many2one('res.users', 'Desbloqueada por', readonly=True, copy=False)
    approved_at = fields.Datetime('Desbloqueada el', readonly=True, copy=False)

    _operation_unique = models.Constraint('unique(operation_id)', 'Ya existe un bloqueo para esta operación.')

    @api.model_create_multi
    def create(self, vals_list):
        # Siempre nace bloqueada: quien crea (la API) no puede crearla aprobada.
        for vals in vals_list:
            vals.update(state='blocked', approved_by=False, approved_at=False)
        return super().create(vals_list)

    def _check_approver(self):
        if not any(self.env.user.has_group(group) for group in APPROVER_GROUPS):
            raise AccessError('Solo un administrador del Punto de Venta puede desbloquear ventas.')

    def action_approve(self):
        """Desbloquear: permite que la API registre la misma operación."""
        self._check_approver()
        pending = self.filtered(lambda block: block.state == 'blocked')
        if not pending:
            raise UserError('La venta ya no está bloqueada.')
        pending.sudo().write({
            'state': 'approved',
            'approved_by': self.env.user.id,
            'approved_at': fields.Datetime.now(),
        })
        return True

    def action_mark_used(self):
        """La API marca la aprobación como usada después de registrar la venta en Odoo."""
        approved = self.filtered(lambda block: block.state == 'approved')
        if approved != self:
            raise UserError('Solo una venta desbloqueada puede marcarse como usada.')
        approved.sudo().write({'state': 'used'})
        return True


class PosSaleBlockLine(models.Model):
    _name = 'pos.sale.block.line'
    _description = 'Producto de una venta POS bloqueada'

    block_id = fields.Many2one('pos.sale.block', required=True, ondelete='cascade', index=True)
    product_id = fields.Many2one('product.product', 'Producto', readonly=True)
    qty = fields.Integer('Cantidad', readonly=True)
    price_unit = fields.Float('Precio unitario', digits=(16, 2), readonly=True)
    subtotal = fields.Float('Subtotal', digits=(16, 2), compute='_compute_subtotal')

    @api.depends('qty', 'price_unit')
    def _compute_subtotal(self):
        for line in self:
            line.subtotal = line.qty * line.price_unit
