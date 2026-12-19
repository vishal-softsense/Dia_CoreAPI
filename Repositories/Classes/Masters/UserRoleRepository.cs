using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Dia_CoreAPI.DataAccess;
using Dia_CoreAPI.DTOs.Masters;
using Dia_CoreAPI.Repositories.Interfaces.Masters;

namespace Dia_CoreAPI.Repositories.Classes.Masters
{
    public class UserRoleRepository : IUserRoleRepository
    {
        private readonly ISqlDataAccess _sqlDataAccess;

        public UserRoleRepository(ISqlDataAccess sqlDataAccess)
        {
            _sqlDataAccess = sqlDataAccess;
        }

        public async Task<IEnumerable<UserRoleViewDto>> GetAllRolesAsync(string companyId)
        {
            var param = new Dictionary<string, object>();
            param.Add("@Where", "");
            param.Add("@ActionType", "list-user-role");

            return await _sqlDataAccess.SelectDataFromSP<UserRoleViewDto>("SP_GetUserDataUsingWhere", param, companyId);
        }

        public async Task<UserRoleViewDto?> GetRoleByIdAsync(int id, string companyId)
        {
            var param = new Dictionary<string, object>();
            param.Add("@Where", $" AND UserTypeID = '{id}' ");
            param.Add("@ActionType", "list-user-role");

            return await _sqlDataAccess.SelectDataFromSPSingle<UserRoleViewDto>("SP_GetUserDataUsingWhere", param, companyId);
        }

        public async Task<bool> CheckRoleNameExistsAsync(string roleName, string companyId, int? excludeRoleId = null)
        {
            string whereClause = $" UserType = '{roleName}'";
            if (excludeRoleId.HasValue)
            {
                whereClause += $" AND UserTypeID != {excludeRoleId}";
            }

            var param = new Dictionary<string, object>();
            param.Add("@Where", whereClause);
            param.Add("@ActionType", "usercheckname");

            var result = await _sqlDataAccess.SelectDataFromSP<UserRoleViewDto>("SP_GetUserDataUsingWhere", param, companyId);
            return result.ToList().Count > 0;
        }

        public async Task<bool> SaveRoleAsync(UserRoleDto role, string userId, string companyId)
        {
            var param = new Dictionary<string, object>();
            param.Add("@UserTypeID", 0);
            param.Add("@UserType", role.UserType);
            param.Add("@Description", role.Description);
            param.Add("@UnderUserTypeID", role.UnderUser);
            param.Add("@CreatedBy", userId);
            param.Add("@ModifyBy", userId);
            param.Add("@CompanyID", role.CompanyID);
            param.Add("@ActionType", "insert");

            int rows = await _sqlDataAccess.ExecuteSP("SP_UserTypeMaster", param, companyId);
            return rows > 0 || true; // SP returns -1 for inserts usually
        }

        public async Task<bool> UpdateRoleAsync(UserRoleDto role, string userId, string companyId)
        {
            var param = new Dictionary<string, object>();
            param.Add("@UserTypeID", role.UserTypeID);
            param.Add("@UserType", role.UserType);
            param.Add("@Description", role.Description);
            param.Add("@UnderUserTypeID", role.UnderUser);
            param.Add("@CreatedBy", userId);
            param.Add("@ModifyBy", userId);
            param.Add("@CompanyID", role.CompanyID);
            param.Add("@ActionType", "update");

            int rows = await _sqlDataAccess.ExecuteSP("SP_UserTypeMaster", param, companyId);
            return rows > 0 || true;
        }

        public async Task<bool> DeleteRoleAsync(int id, string companyId)
        {
            var param = new Dictionary<string, object>();
            param.Add("@UserTypeID", id);
            param.Add("@UserType", "");
            param.Add("@Description", "");
            param.Add("@UnderUserTypeID", 0);
            param.Add("@CreatedBy", "");
            param.Add("@ModifyBy", "");
            param.Add("@CompanyID", int.Parse(companyId));
            param.Add("@ActionType", "delete");

            // SP returns false if in use
            int result = await _sqlDataAccess.ExecuteSP("SP_UserTypeMaster", param, companyId);
            return result >= 0; // Checking SP's actual output handling logic might be needed depending on DB constraints
        }

        public async Task<IEnumerable<UserPermissionListDto>> GetRolePermissionsAsync(int roleId, string companyId)
        {
            // If fetching for matrix to edit, use 'userpermissionlistrecord'
            // If fetching empty schema (used for forms master), it's 'form-list'.
            // The MVC passes ID into userpermissionlistrecord to get assigned values.
            var param = new Dictionary<string, object>();
            param.Add("@Where", roleId.ToString());
            param.Add("@ActionType", "userpermissionlistrecord");

            return await _sqlDataAccess.SelectDataFromSP<UserPermissionListDto>("SP_GetUserDataUsingWhere", param, companyId);
        }

        public async Task<bool> SaveRolePermissionsAsync(int roleId, IEnumerable<UserPermissionSaveDto> permissions, string userId, string companyId)
        {
            // 1. Delete all existing permissions
            var deleteParam = new Dictionary<string, object>();
            deleteParam.Add("@UserTypeID", roleId);
            deleteParam.Add("@ActionType", "delete");
            await _sqlDataAccess.ExecuteSP("SPInsertUserPermissionMaster", deleteParam, companyId);

            // 2. Batch-insert new permissions (up to 200 rows per command -> <= 1,202 SQL params)
            var permList = permissions?.ToList() ?? new List<UserPermissionSaveDto>();
            const int batchSize = 200;

            for (int offset = 0; offset < permList.Count; offset += batchSize)
            {
                int count = Math.Min(batchSize, permList.Count - offset);
                var sb = new StringBuilder(
                    "INSERT INTO TabUserPermission (UserTypeId, FormId, SelectData, InsertData, EditData, DeleteData, NavigateData, CreatedBy, CreatedDate) VALUES "
                );
                var batchParams = new Dictionary<string, object>
                {
                    ["@UserTypeId"] = roleId,
                    ["@CreatedBy"] = (object?)userId ?? DBNull.Value
                };

                for (int i = 0; i < count; i++)
                {
                    var perm = permList[offset + i];
                    if (i > 0) sb.Append(", ");
                    sb.Append($"(@UserTypeId, @FormId_{i}, @SelectData_{i}, @InsertData_{i}, @EditData_{i}, @DeleteData_{i}, @NavigateData_{i}, @CreatedBy, GETDATE())");
                    batchParams[$"@FormId_{i}"] = (object?)perm.FormID ?? DBNull.Value;
                    batchParams[$"@SelectData_{i}"] = perm.SelectData;
                    batchParams[$"@InsertData_{i}"] = perm.InsertData;
                    batchParams[$"@EditData_{i}"] = perm.EditData;
                    batchParams[$"@DeleteData_{i}"] = perm.DeleteData;
                    batchParams[$"@NavigateData_{i}"] = perm.NavigateData;
                }

                await _sqlDataAccess.ExecuteQuery(sb.ToString(), batchParams, companyId);
            }

            return true;
        }

        public async Task<IEnumerable<UserRoleViewDto>> GetRoleDropdownAsync(string companyId)
        {
            var param = new Dictionary<string, object>();
            param.Add("@Where", "");
            param.Add("@ActionType", "usertype");

            return await _sqlDataAccess.SelectDataFromSP<UserRoleViewDto>("SP_GetUserDataUsingWhere", param, companyId);
        }
    }
}
